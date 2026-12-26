namespace AnaliseDocumentos.Domain.Documents;

/// <summary>Estado e conteúdo extraído de uma página. Permite retomar o processamento sem refazer o que já foi feito.</summary>
public sealed class DocumentPage
{
    public const int MaxLimitationLength = 500;

    private DocumentPage()
    {
    }

    internal DocumentPage(Guid documentId, int number)
    {
        DocumentId = documentId;
        Number = number;
        Status = PageStatus.Pending;
    }

    public Guid DocumentId { get; private set; }

    public int Number { get; private set; }

    public PageStatus Status { get; private set; }

    public string? Text { get; private set; }

    public int WordCount { get; private set; }

    public TextSource TextSource { get; private set; }

    /// <summary>Confiança média do OCR (0 a 100), quando o texto veio do OCR.</summary>
    public double? OcrConfidence { get; private set; }

    /// <summary>Estrutura da página em JSON: blocos com papel (título, subtítulo, parágrafo, nota de rodapé, referência, lista).</summary>
    public string? BlocksJson { get; private set; }

    /// <summary>Posição das palavras reconhecidas pelo OCR (camada de texto para selecionar e destacar).</summary>
    public string? OcrLayoutJson { get; private set; }

    /// <summary>Imagens embutidas na página.</summary>
    public int ImageCount { get; private set; }

    /// <summary>Quantidade de traços vetoriais (linhas, retângulos, curvas): indica gráfico, tabela ou diagrama desenhado.</summary>
    public int VectorPathCount { get; private set; }

    /// <summary>Explicação mostrada ao usuário quando a página não pôde ser lida por completo.</summary>
    public string? Limitation { get; private set; }

    public PageVisualStatus VisualStatus { get; private set; }

    public string? VisualLimitation { get; private set; }

    /// <summary>Texto do PDF. Página sem texto fica pendente de OCR (não vira "pronta" em silêncio).</summary>
    public void SetText(string text, string? blocksJson = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var clean = text.Trim();
        Text = clean;
        BlocksJson = blocksJson;
        WordCount = CountWords(clean);
        TextSource = WordCount == 0 ? TextSource.None : TextSource.TextLayer;
        OcrConfidence = null;
        OcrLayoutJson = null;
        if (WordCount == 0)
        {
            Status = PageStatus.NoText;
            Limitation = "Esta página não tem texto selecionável (pode ser imagem ou digitalização).";
        }
        else
        {
            Status = PageStatus.Done;
            Limitation = null;
        }
    }

    /// <summary>Resultado do OCR para uma página sem texto selecionável.</summary>
    public void SetOcrText(string text, double confidence, string? blocksJson = null, string? layoutJson = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var clean = text.Trim();
        var words = CountWords(clean);
        if (words == 0)
        {
            Status = PageStatus.NoText;
            TextSource = TextSource.None;
            Text = string.Empty;
            WordCount = 0;
            OcrConfidence = confidence;
            Limitation = "Não foi encontrado texto nesta página, nem com reconhecimento de texto (OCR). Ela pode conter só imagem ou desenho.";
            return;
        }

        Status = PageStatus.Done;
        TextSource = TextSource.Ocr;
        Text = clean;
        BlocksJson = blocksJson;
        OcrLayoutJson = layoutJson;
        WordCount = words;
        OcrConfidence = Math.Round(Math.Clamp(confidence, 0, 100), 1);
        Limitation = confidence < 70
            ? $"Texto reconhecido por OCR com baixa confiança ({OcrConfidence:0}%). Pode haver palavras erradas; confira no PDF."
            : null;
    }

    public void SetOcrUnavailable(string reason) => Limitation = Clip(reason);

    /// <summary>Registra o que há de visual na página e se ela precisa de análise de gráficos/tabelas.</summary>
    public void SetVisuals(int imageCount, int vectorPathCount, bool needsAnalysis)
    {
        ImageCount = Math.Max(0, imageCount);
        VectorPathCount = Math.Max(0, vectorPathCount);
        VisualStatus = needsAnalysis ? PageVisualStatus.Pending : PageVisualStatus.NotNeeded;
        VisualLimitation = null;
    }

    public void VisualDone()
    {
        VisualStatus = PageVisualStatus.Done;
        VisualLimitation = null;
    }

    public void VisualFailed(string reason)
    {
        VisualStatus = PageVisualStatus.Failed;
        VisualLimitation = Clip(reason);
    }

    public void VisualUnavailable(string reason)
    {
        VisualStatus = PageVisualStatus.Unavailable;
        VisualLimitation = Clip(reason);
    }

    /// <summary>Volta para pendente (reanálise depois de configurar a IA ou liberar a cota).</summary>
    public void ResetVisual()
    {
        if (VisualStatus is PageVisualStatus.Unavailable or PageVisualStatus.Failed)
        {
            VisualStatus = PageVisualStatus.Pending;
            VisualLimitation = null;
        }
    }

    public void SetFailed(string reason)
    {
        Status = PageStatus.Failed;
        Text = null;
        WordCount = 0;
        TextSource = TextSource.None;
        Limitation = Clip(reason);
    }

    private static int CountWords(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static string Clip(string value) => value.Length <= MaxLimitationLength ? value : value[..MaxLimitationLength];
}
