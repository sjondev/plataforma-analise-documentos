namespace AnaliseDocumentos.Application.Analysis;

/// <summary>Onde ficam as imagens das páginas (desenhadas pelo worker de PDF para a análise visual).</summary>
public static class PageImages
{
    /// <summary>Prefixo de todos os arquivos derivados do documento.</summary>
    public static string Prefix(string documentStorageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentStorageKey);
        return documentStorageKey.EndsWith(".pdf", StringComparison.Ordinal) ? documentStorageKey[..^4] + "/" : documentStorageKey + "/";
    }

    public static string Key(string documentStorageKey, int page) => $"{Prefix(documentStorageKey)}pages/{page:D5}.png";
}
