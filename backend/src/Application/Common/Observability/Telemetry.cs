using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace AnaliseDocumentos.Application.Common.Observability;

/// <summary>
/// Métricas e traces de negócio da plataforma. Usa só System.Diagnostics (sem depender do OpenTelemetry aqui):
/// o OpenTelemetry, configurado na infraestrutura, coleta e exporta o que for registrado nestes nomes.
/// </summary>
public static class Telemetry
{
    public const string Name = "AnaliseDocumentos";

    public static readonly ActivitySource Source = new(Name);
    private static readonly Meter Meter = new(Name);

    /// <summary>PDFs aceitos no envio (depois do antivírus e da validação).</summary>
    public static readonly Counter<long> DocumentsUploaded = Meter.CreateCounter<long>("documentos.enviados", "{documento}");

    /// <summary>Documentos que terminaram o processamento; tag <c>resultado</c> = pronto | falha.</summary>
    public static readonly Counter<long> DocumentsProcessed = Meter.CreateCounter<long>("documentos.processados", "{documento}");

    /// <summary>Tempo de processamento de um documento (texto, OCR, estrutura), em segundos.</summary>
    public static readonly Histogram<double> ProcessingDuration = Meter.CreateHistogram<double>("documentos.processamento.duracao", "s");

    /// <summary>Páginas processadas; tag <c>origem</c> = texto | ocr | sem_texto.</summary>
    public static readonly Counter<long> PagesProcessed = Meter.CreateCounter<long>("paginas.processadas", "{pagina}");

    /// <summary>Chamadas à IA; tags <c>operacao</c>, <c>modelo</c> e <c>resultado</c> = ok | erro.</summary>
    public static readonly Counter<long> AiCalls = Meter.CreateCounter<long>("ia.chamadas", "{chamada}");

    /// <summary>Tokens de IA; tags <c>operacao</c>, <c>modelo</c> e <c>tipo</c> = entrada | saida.</summary>
    public static readonly Counter<long> AiTokens = Meter.CreateCounter<long>("ia.tokens", "{token}");

    /// <summary>Custo estimado de IA em dólares; tags <c>operacao</c> e <c>modelo</c>.</summary>
    public static readonly Counter<double> AiCostUsd = Meter.CreateCounter<double>("ia.custo", "{dolar}", "Custo estimado em dólares (US$).");

    /// <summary>Duração das chamadas à IA, em segundos.</summary>
    public static readonly Histogram<double> AiDuration = Meter.CreateHistogram<double>("ia.duracao", "s");
}
