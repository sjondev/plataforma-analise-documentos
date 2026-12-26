using System.ComponentModel.DataAnnotations;

namespace AnaliseDocumentos.Workers.Processing;

/// <summary>Papel do processo. Separar isola o leitor de PDF (sem internet) das chamadas à IA (com internet).</summary>
public enum WorkerRole
{
    /// <summary>Tudo no mesmo processo (desenvolvimento e testes).</summary>
    All,

    /// <summary>Lê PDFs, OCR, imagens das páginas e índice de busca. Roda sem acesso à internet.</summary>
    Pdf,

    /// <summary>Análise visual e modos de análise com IA. Não abre PDFs.</summary>
    Ai,
}

public sealed class WorkerOptions
{
    public const string Section = "Worker";

    public WorkerRole Role { get; set; } = WorkerRole.All;

    /// <summary>Análises de IA ao mesmo tempo por processo.</summary>
    [Range(1, 32)]
    public int ConcurrentAiJobs { get; set; } = 2;

    /// <summary>Tempo máximo de uma análise ou análise visual de documento.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "06:00:00")]
    public TimeSpan AiJobTimeout { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Resolução das imagens de página para a análise visual (o lado maior é limitado a 1600 px).</summary>
    [Range(72, 300)]
    public int VisualDpi { get; set; } = 150;

    /// <summary>Quantos documentos este worker processa ao mesmo tempo.</summary>
    [Range(1, 64)]
    public int ConcurrentDocuments { get; set; } = 2;

    /// <summary>Tempo máximo por documento. Passou disso, o documento falha (evita travar a fila com arquivos-bomba).</summary>
    [Range(typeof(TimeSpan), "00:00:10", "02:00:00")]
    public TimeSpan DocumentTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Áudios gerados ao mesmo tempo por processo (cada um usa o serviço de voz, que é pesado em CPU).</summary>
    [Range(1, 16)]
    public int ConcurrentAudioJobs { get; set; } = 1;

    /// <summary>Tempo máximo para gerar um áudio (um livro inteiro numa CPU modesta leva algumas horas).</summary>
    [Range(typeof(TimeSpan), "00:01:00", "24:00:00")]
    public TimeSpan AudioJobTimeout { get; set; } = TimeSpan.FromHours(6);

    /// <summary>Intervalo mínimo entre avisos de progresso enviados ao navegador.</summary>
    public TimeSpan ProgressInterval { get; set; } = TimeSpan.FromMilliseconds(400);
}
