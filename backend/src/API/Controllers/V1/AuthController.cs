using System.Security.Claims;
using AnaliseDocumentos.Api.Security;
using AnaliseDocumentos.Application.Auth;
using AnaliseDocumentos.Application.Common.Auditing;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Infrastructure.Identity;
using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Cadastro, login e logout do app web (cookie HttpOnly + token antiforgery).</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/auth")]
public sealed class AuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    SessionStore sessions,
    IAuditLog audit,
    IAntiforgery antiforgery,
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

    /// <summary>Cria uma conta. Não faz login automaticamente.</summary>
    [HttpPost("register")]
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

        await audit.RecordAsync(AuditEventTypes.UserRegistered, user.Id, cancellationToken: cancellationToken);
        return StatusCode(StatusCodes.Status201Created);
    }

    /// <summary>Entra na conta e cria uma sessão. Depois do login, peça um novo token em /auth/csrf.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status423Locked)]
    public async Task<ActionResult<CurrentUserResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            await audit.RecordAsync(AuditEventTypes.LoginFailed, null, details: new Dictionary<string, string?> { ["reason"] = "unknown_email" }, cancellationToken: cancellationToken);
            return InvalidCredentials();
        }

        var check = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            await audit.RecordAsync(AuditEventTypes.AccountLockedOut, user.Id, cancellationToken: cancellationToken);
            return Problem(
                title: "Conta bloqueada temporariamente",
                detail: "Muitas tentativas de login erradas. Tente de novo em alguns minutos.",
                statusCode: StatusCodes.Status423Locked);
        }

        if (!check.Succeeded)
        {
            await audit.RecordAsync(AuditEventTypes.LoginFailed, user.Id, details: new Dictionary<string, string?> { ["reason"] = "wrong_password" }, cancellationToken: cancellationToken);
            return InvalidCredentials();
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
