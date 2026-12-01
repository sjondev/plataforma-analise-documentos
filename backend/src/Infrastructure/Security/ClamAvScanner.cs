using System.ComponentModel.DataAnnotations;
using AnaliseDocumentos.Application.Common.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using nClam;

namespace AnaliseDocumentos.Infrastructure.Security;

public sealed class MalwareScanOptions
{
    public const string Section = "MalwareScan";

    [Required(ErrorMessage = "MalwareScan:Host não configurado.")]
    public string Host { get; set; } = string.Empty;

    [Range(1, 65535)]
    public int Port { get; set; } = 3310;

    /// <summary>Limite enviado ao clamd (precisa ser ≥ ao tamanho máximo de upload e ao StreamMaxLength do clamd).</summary>
    public long MaxStreamSize { get; set; } = 110L * 1024 * 1024;
}

/// <summary>Antivírus ClamAV via clamd (INSTREAM). Se o clamd não responder, o upload é recusado.</summary>
internal sealed partial class ClamAvScanner(IOptions<MalwareScanOptions> options, ILogger<ClamAvScanner> logger) : IMalwareScanner
{
    public async Task<MalwareScanResult> ScanAsync(Stream content, CancellationToken cancellationToken)
    {
        var client = new ClamClient(options.Value.Host, options.Value.Port) { MaxStreamSize = options.Value.MaxStreamSize };
        try
        {
            var result = await client.SendAndScanFileAsync(content, cancellationToken);
            switch (result.Result)
            {
                case ClamScanResults.Clean:
                    return new MalwareScanResult(MalwareScanVerdict.Clean);
                case ClamScanResults.VirusDetected:
                    return new MalwareScanResult(MalwareScanVerdict.Infected, result.InfectedFiles?.FirstOrDefault()?.VirusName);
                default:
                    LogScanError(logger, result.RawResult);
                    return new MalwareScanResult(MalwareScanVerdict.Unavailable);
            }
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or IOException or InvalidOperationException or MaxStreamSizeExceededException)
        {
            LogUnavailable(logger, e);
            return new MalwareScanResult(MalwareScanVerdict.Unavailable);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Antivírus retornou erro: {Raw}")]
    private static partial void LogScanError(ILogger logger, string raw);

    [LoggerMessage(Level = LogLevel.Error, Message = "Antivírus indisponível")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}
