using System.Security.Claims;
using System.Text;
using AnaliseDocumentos.Api.Security;
using AnaliseDocumentos.Application.Auth;
using AnaliseDocumentos.Application.Common.Auditing;
using AnaliseDocumentos.Application.Common.Email;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Infrastructure.Configuration;
using AnaliseDocumentos.Infrastructure.Identity;
using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Cadastro, login e logout: app web (cookie HttpOnly + token antiforgery) e aplicativo do celular (tokens).</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/auth")]
public sealed partial class AuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    SessionStore sessions,
    IAuditLog audit,
    IAntiforgery antiforgery,
    IEmailSender email,
    IOptions<AppUrlOptions> urls,
    ILogger<AuthController> logger,
    IOptionsMonitor<BearerTokenOptions> bearerOptions,
    TimeProvider clock) : ControllerBase
{
    /// <summary>
    /// Entrega o token antiforgery. Chame ao abrir o app e de novo depois de login/logout;
    /// envie o valor no cabeçalho X-XSRF-TOKEN em toda requisição POST, PUT, PATCH e DELETE.
    /// </summary>
    [HttpGet("csrf")]
    [AllowAnonymous]
    [ProducesResponseType<CsrfTokenResponse>(StatusCodes.Status200OK)]
    public ActionResult<CsrfTokenResponse> GetCsrfToken()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        Response.Headers.CacheControl = "no-store";
        return Ok(new CsrfTokenResponse(tokens.RequestToken!, AuthenticationSetup.CsrfHeader));
    }

    /// <summary>Cria uma conta e envia o e-mail de confirmação. Não faz login automaticamente.</summary>
    [HttpPost("register")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var email = request.Email.Trim();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            CreatedAt = clock.GetUtcNow(),
        };

        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
            {
                throw new ConflictException("Já existe uma conta com este e-mail.");
            }

            throw new ValidationFailedException(new Dictionary<string, string[]>
            {
                ["password"] = result.Errors.Select(e => TranslateIdentityError(e)).Distinct().ToArray(),
            });
        }

        await users.AddToRoleAsync(user, Roles.User);
        await audit.RecordAsync(AuditEventTypes.UserRegistered, user.Id, cancellationToken: cancellationToken);
        await SendConfirmationAsync(user, cancellationToken);
        return StatusCode(StatusCodes.Status201Created);
    }

    /// <summary>Entra na conta e cria uma sessão. Depois do login, peça um novo token em /auth/csrf.</summary>
    [HttpPost("login")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [AllowAnonymous]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status423Locked)]
    public async Task<ActionResult<CurrentUserResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (user, error) = await CheckCredentialsAsync(request.Email, request.Password, cancellationToken);
        if (user is null)
        {
            return error!;
        }

        var session = await sessions.CreateAsync(user.Id, request.RememberMe, Request.Headers.UserAgent.ToString(), cancellationToken);
        await signIn.SignInWithClaimsAsync(user, request.RememberMe, [new Claim(AuthenticationSetup.SessionClaim, session.Id.ToString())]);
        await audit.RecordAsync(AuditEventTypes.LoginSucceeded, user.Id, "session", session.Id.ToString(), cancellationToken: cancellationToken);

        return Ok(await ToResponseAsync(user));
    }

    /// <summary>Sai da conta e encerra a sessão no servidor (o cookie antigo deixa de funcionar).</summary>
    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (Guid.TryParse(User.FindFirstValue(AuthenticationSetup.SessionClaim), out var sessionId))
        {
            await sessions.RevokeAsync(sessionId, userId, cancellationToken);
        }

        await signIn.SignOutAsync();
        await audit.RecordAsync(AuditEventTypes.LoggedOut, userId, cancellationToken: cancellationToken);
        return NoContent();
    }

    /// <summary>Confirma o e-mail com o link recebido.</summary>
    [HttpPost("confirm-email")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null || DecodeToken(request.Token) is not { } token
            || !(await users.ConfirmEmailAsync(user, token)).Succeeded)
        {
            throw InvalidLink();
        }

        await audit.RecordAsync(AuditEventTypes.EmailConfirmed, user.Id, cancellationToken: cancellationToken);
        return NoContent();
    }

    /// <summary>Reenvia o link de confirmação. Sempre responde 202, exista ou não a conta.</summary>
    [HttpPost("resend-confirmation")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ResendConfirmation(EmailOnlyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is not null && !user.EmailConfirmed)
        {
            await SendConfirmationAsync(user, cancellationToken);
        }

        return Accepted();
    }

    /// <summary>Envia o link para criar nova senha. Sempre responde 202, exista ou não a conta.</summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ForgotPassword(EmailOnlyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is not null)
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var link = BuildLink("redefinir-senha", user.Id, token);
            await TrySendAsync(AccountEmails.PasswordReset(user.Email!, user.DisplayName, link), cancellationToken);
            await audit.RecordAsync(AuditEventTypes.PasswordResetRequested, user.Id, cancellationToken: cancellationToken);
        }

        return Accepted();
    }

    /// <summary>Cria a nova senha com o link recebido e encerra todas as sessões abertas.</summary>
    [HttpPost("reset-password")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null || DecodeToken(request.Token) is not { } token)
        {
            throw InvalidLink();
        }

        var result = await users.ResetPasswordAsync(user, token, request.NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == "InvalidToken"))
            {
                throw InvalidLink();
            }

            throw new ValidationFailedException(new Dictionary<string, string[]>
            {
                ["newPassword"] = result.Errors.Select(TranslateIdentityError).Distinct().ToArray(),
            });
        }

        // Quem tinha a senha antiga (ou um cookie roubado) perde o acesso.
        await sessions.RevokeAllAsync(user.Id, cancellationToken);
        await users.ResetAccessFailedCountAsync(user);
        await users.SetLockoutEndDateAsync(user, null);
        // Quem consegue abrir o link recebeu o e-mail: isso também confirma o endereço.
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await users.UpdateAsync(user);
        }

        await audit.RecordAsync(AuditEventTypes.PasswordReset, user.Id, cancellationToken: cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Login do aplicativo do celular. Devolve um access token de 15 minutos (cabeçalho Authorization: Bearer)
    /// e um refresh token para guardar no armazenamento seguro do aparelho. Não usa cookie nem token antiforgery:
    /// envie o cabeçalho X-App-Client.
    /// </summary>
    [HttpPost("app/login")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [AllowAnonymous]
    [ProducesResponseType<AppTokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status423Locked)]
    public async Task<ActionResult<AppTokenResponse>> AppLogin(AppLoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (user, error) = await CheckCredentialsAsync(request.Email, request.Password, cancellationToken);
        if (user is null)
        {
            return error!;
        }

        var (session, refreshToken) = await sessions.CreateForAppAsync(user.Id, Request.Headers.UserAgent.ToString(), cancellationToken);
        await audit.RecordAsync(AuditEventTypes.LoginSucceeded, user.Id, "session", session.Id.ToString(), new Dictionary<string, string?> { ["client"] = "app" }, cancellationToken);
        return Ok(await IssueAppTokensAsync(user, session.Id, refreshToken));
    }

    /// <summary>
    /// Troca o refresh token por um access token novo e um refresh token novo (o anterior deixa de valer).
    /// Usar de novo um refresh token já trocado encerra a sessão: é sinal de que foi copiado.
    /// </summary>
    [HttpPost("app/refresh")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [AllowAnonymous]
    [ProducesResponseType<AppTokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AppTokenResponse>> AppRefresh(AppRefreshRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await sessions.RefreshAsync(request.RefreshToken, cancellationToken);
        if (result?.RefreshToken is null)
        {
            if (result?.ReuseDetected == true)
            {
                await audit.RecordAsync(AuditEventTypes.LoggedOut, result.Session.UserId, "session", result.Session.Id.ToString(),
                    new Dictionary<string, string?> { ["reason"] = "refresh_token_reused" }, cancellationToken);
            }

            return SessionExpired();
        }

        var user = await users.FindByIdAsync(result.Session.UserId.ToString());
        if (user is null)
        {
            return SessionExpired();
        }

        return Ok(await IssueAppTokensAsync(user, result.Session.Id, result.RefreshToken));
    }

    /// <summary>Sai da conta no aplicativo: encerra a sessão do refresh token. Sempre 204.</summary>
    [HttpPost("app/logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> AppLogout(AppRefreshRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await sessions.RevokeByRefreshTokenAsync(request.RefreshToken, cancellationToken) is { } userId)
        {
            await audit.RecordAsync(AuditEventTypes.LoggedOut, userId, details: new Dictionary<string, string?> { ["client"] = "app" }, cancellationToken: cancellationToken);
        }

        return NoContent();
    }

    private async Task<AppTokenResponse> IssueAppTokensAsync(ApplicationUser user, Guid sessionId, string refreshToken)
    {
        var principal = await signIn.CreateUserPrincipalAsync(user);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(AuthenticationSetup.SessionClaim, sessionId.ToString()));
        var now = clock.GetUtcNow();
        var expiresAt = now.Add(AuthenticationSetup.AppAccessTokenLifetime);
        var protector = bearerOptions.Get(AuthenticationSetup.AppScheme).BearerTokenProtector;
        var ticket = new AuthenticationTicket(principal, new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = expiresAt }, AuthenticationSetup.AppScheme);
        return new AppTokenResponse(protector.Protect(ticket), expiresAt, refreshToken, await ToResponseAsync(user));
    }

    private ObjectResult SessionExpired() => Problem(
        title: "Sessão encerrada",
        detail: "Entre de novo na sua conta.",
        statusCode: StatusCodes.Status401Unauthorized);

    /// <summary>Usuário logado. Responde 401 se não houver sessão válida.</summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<CurrentUserResponse>> Me()
    {
        var user = await users.GetUserAsync(User);
        return user is null ? Unauthorized() : Ok(await ToResponseAsync(user));
    }

    /// <summary>Confere e-mail, senha, bloqueio e confirmação. Mesmas regras para o app web e o aplicativo.</summary>
    private async Task<(ApplicationUser? User, ActionResult? Error)> CheckCredentialsAsync(string email, string password, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            await audit.RecordAsync(AuditEventTypes.LoginFailed, null, details: new Dictionary<string, string?> { ["reason"] = "unknown_email" }, cancellationToken: cancellationToken);
            return (null, InvalidCredentials());
        }

        var check = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            await audit.RecordAsync(AuditEventTypes.AccountLockedOut, user.Id, cancellationToken: cancellationToken);
            return (null, Problem(
                title: "Conta bloqueada temporariamente",
                detail: "Muitas tentativas de login erradas. Tente de novo em alguns minutos.",
                statusCode: StatusCodes.Status423Locked));
        }

        if (check.IsNotAllowed)
        {
            // O Identity checa a confirmação antes da senha. Conferimos a senha para não revelar
            // a quem não sabe a senha que a conta existe.
            if (!await users.CheckPasswordAsync(user, password))
            {
                await users.AccessFailedAsync(user);
                await audit.RecordAsync(AuditEventTypes.LoginFailed, user.Id, details: new Dictionary<string, string?> { ["reason"] = "wrong_password" }, cancellationToken: cancellationToken);
                return (null, InvalidCredentials());
            }

            return (null, Problem(
                title: "E-mail não confirmado",
                detail: "Confirme seu e-mail pelo link que enviamos antes de entrar. Você pode pedir um novo link.",
                statusCode: StatusCodes.Status403Forbidden));
        }

        if (!check.Succeeded)
        {
            await audit.RecordAsync(AuditEventTypes.LoginFailed, user.Id, details: new Dictionary<string, string?> { ["reason"] = "wrong_password" }, cancellationToken: cancellationToken);
            return (null, InvalidCredentials());
        }

        return (user, null);
    }

    private async Task SendConfirmationAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var link = BuildLink("confirmar-email", user.Id, token);
        await TrySendAsync(AccountEmails.Confirmation(user.Email!, user.DisplayName, link), cancellationToken);
    }

    /// <summary>Falha de e-mail não derruba o cadastro: o usuário pode pedir o reenvio. O erro fica no log.</summary>
    private async Task TrySendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await email.SendAsync(message, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogEmailFailed(logger, ex, message.Subject);
        }
    }

    private Uri BuildLink(string path, Guid userId, string token)
    {
        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var baseUrl = urls.Value.FrontendBaseUrl.TrimEnd('/');
        return new Uri(QueryHelpers.AddQueryString($"{baseUrl}/{path}", new Dictionary<string, string?>
        {
            ["userId"] = userId.ToString(),
            ["token"] = encoded,
        }));
    }

    private static string? DecodeToken(string encoded)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encoded));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static ValidationFailedException InvalidLink() => new(new Dictionary<string, string[]>
    {
        ["token"] = ["Este link é inválido ou expirou. Peça um novo."],
    });

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao enviar e-mail '{Subject}'")]
    private static partial void LogEmailFailed(ILogger logger, Exception exception, string subject);

    private ObjectResult InvalidCredentials() => Problem(
        title: "Não foi possível entrar",
        detail: "E-mail ou senha incorretos.",
        statusCode: StatusCodes.Status401Unauthorized);

    private async Task<CurrentUserResponse> ToResponseAsync(ApplicationUser user) =>
        new(user.Id, user.Email!, user.DisplayName, [.. await users.GetRolesAsync(user)]);

    private static string TranslateIdentityError(IdentityError error) => error.Code switch
    {
        "PasswordTooShort" => "A senha é curta demais.",
        "PasswordRequiresUniqueChars" => "A senha precisa ter mais caracteres diferentes.",
        "InvalidEmail" => "Informe um e-mail válido.",
        _ => "Não foi possível usar esta senha.",
    };
}

public sealed record CsrfTokenResponse(string Token, string HeaderName);

/// <summary>Tokens do aplicativo. O access token vai no cabeçalho Authorization: Bearer até <see cref="AccessTokenExpiresAt"/>.</summary>
public sealed record AppTokenResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, CurrentUserResponse User);
