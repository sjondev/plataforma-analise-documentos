using System.Security.Claims;
using AnaliseDocumentos.Api.Security;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Privacy;
using AnaliseDocumentos.Infrastructure.Privacy;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using AnaliseDocumentos.Infrastructure.Identity;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Direitos do titular dos dados (LGPD): baixar todos os dados e excluir a conta. Termos aceitos.</summary>
[ApiController]
[ApiVersion(1.0)]
[Authorize]
[Route("api/v{version:apiVersion}/account")]
public sealed class AccountController(AccountDataService data, ConfidentialModeService confidential, SignInManager<ApplicationUser> signIn) : ControllerBase
{
    /// <summary>
    /// Termo do modo sigiloso (versão atual e texto) e o último aceite do usuário. Se <c>needsAcceptance</c> for
    /// verdadeiro, o app mostra o termo antes de abrir um documento sigiloso.
    /// </summary>
    [HttpGet("terms/confidential-mode")]
    [ProducesResponseType<ConfidentialTermResponse>(StatusCodes.Status200OK)]
    public Task<ConfidentialTermResponse> ConfidentialTerm(CancellationToken ct) => confidential.GetAsync(ct);

    /// <summary>
    /// Grava o aceite do termo do modo sigiloso, com a versão, a data e o navegador ou aparelho. Se a versão enviada
    /// não for a atual (o termo mudou), responde 409 e o app precisa mostrar o texto novo.
    /// </summary>
    [HttpPost("terms/confidential-mode/acceptances")]
    [ProducesResponseType<ConfidentialTermResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ConfidentialTermResponse> AcceptConfidentialTerm(AcceptTermRequest request, CancellationToken ct)
        => confidential.AcceptAsync(request, Request.Headers.UserAgent.ToString(), ct);

    /// <summary>
    /// Baixa um ZIP com todos os seus dados: conta, documentos (PDF original, texto de cada página), análises,
    /// conversas, estudo, anotações, uso de IA, sessões e registro de atividades.
    /// </summary>
    [HttpGet("export")]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [Produces("application/zip")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Export(CancellationToken ct)
    {
        var zip = await data.ExportAsync(UserId, ct);
        return File(zip, "application/zip", $"meus-dados-{DateTime.UtcNow:yyyy-MM-dd}.zip");
    }

    /// <summary>
    /// Exclui a conta e todos os dados, de forma definitiva. Pede a senha de novo. Os arquivos no armazenamento e o
    /// índice de busca são apagados em seguida pelos workers. Fica apenas o registro de atividades, pelo prazo legal.
    /// </summary>
    [HttpDelete]
    [EnableRateLimiting(HttpSecuritySetup.AuthRateLimit)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete(DeleteAccountRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrEmpty(request.Password) || !await data.DeleteAccountAsync(UserId, request.Password, ct))
        {
            throw new ValidationFailedException(new Dictionary<string, string[]>
            {
                [nameof(request.Password)] = ["Senha incorreta."],
            });
        }

        await signIn.SignOutAsync();
        return NoContent();
    }

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

public sealed record DeleteAccountRequest(string Password);
