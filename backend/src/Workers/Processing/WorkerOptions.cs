using System.ComponentModel.DataAnnotations;

namespace AnaliseDocumentos.Workers.Processing;

public sealed class WorkerOptions
{
    public const string Section = "Worker";

    /// <summary>Quantos documentos este worker processa ao mesmo tempo.</summary>
    [Range(1, 64)]
    public int ConcurrentDocuments { get; set; } = 2;

    /// <summary>Tempo máximo por documento. Passou disso, o documento falha (evita travar a fila com arquivos-bomba).</summary>
    [Range(typeof(TimeSpan), "00:00:10", "02:00:00")]
    public TimeSpan DocumentTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Intervalo mínimo entre avisos de progresso enviados ao navegador.</summary>
    public TimeSpan ProgressInterval { get; set; } = TimeSpan.FromMilliseconds(400);
}
