using System.Reflection;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Informações públicas da API, usadas pelo frontend para mostrar a versão e checar compatibilidade.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/system")]
public sealed class SystemController(IHostEnvironment environment) : ControllerBase
{
    /// <summary>Versão do backend e ambiente em execução.</summary>
    [HttpGet("info")]
    [AllowAnonymous]
    [ProducesResponseType<SystemInfoResponse>(StatusCodes.Status200OK)]
    public ActionResult<SystemInfoResponse> GetInfo()
    {
        var version = typeof(SystemController).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        return Ok(new SystemInfoResponse(version, environment.EnvironmentName));
    }
}

public sealed record SystemInfoResponse(string Version, string Environment);
