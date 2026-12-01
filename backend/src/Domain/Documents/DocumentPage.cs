namespace AnaliseDocumentos.Domain.Documents;

/// <summary>Estado e conteúdo extraído de uma página. Permite retomar o processamento sem refazer o que já foi feito.</summary>
public sealed class DocumentPage
{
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

    /// <summary>Explicação mostrada ao usuário quando a página não pôde ser lida por completo.</summary>
    public string? Limitation { get; private set; }

    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var clean = text.Trim();
        Text = clean;
        WordCount = clean.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (WordCount == 0)
        {
            Status = PageStatus.NoText;
            Limitation = "Esta página não tem texto selecionável (pode ser imagem ou digitalização). O reconhecimento de texto (OCR) chega numa próxima versão.";
        }
        else
        {
            Status = PageStatus.Done;
            Limitation = null;
        }
    }

    public void SetFailed(string reason)
    {
        Status = PageStatus.Failed;
        Text = null;
        WordCount = 0;
        Limitation = reason.Length <= 500 ? reason : reason[..500];
    }
}
