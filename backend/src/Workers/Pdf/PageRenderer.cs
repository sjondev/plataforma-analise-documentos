using System.Runtime.Versioning;
using PDFtoImage;

namespace AnaliseDocumentos.Workers.Pdf;

/// <summary>
/// Desenha uma página como PNG (PDFium). Usado para o OCR e para a análise visual por IA.
/// O tamanho é limitado para não estourar memória com páginas gigantes.
/// </summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
public static class PageRenderer
{
    /// <summary>Lado máximo da imagem em pixels.</summary>
    public const int MaxSide = 3000;

    // O PDFium não é seguro para várias threads ao mesmo tempo.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Tamanho da página em pontos (1/72 pol.), usado para limitar a resolução.</summary>
    public static async Task<byte[]> RenderPngAsync(string pdfPath, int pageNumber, double pageWidthPoints, double pageHeightPoints, int dpi, CancellationToken ct)
    {
        var scale = dpi / 72.0;
        var longest = Math.Max(pageWidthPoints, pageHeightPoints) * scale;
        if (longest > MaxSide)
        {
            dpi = Math.Max(50, (int)(dpi * MaxSide / longest));
        }

        await Gate.WaitAsync(ct);
        try
        {
            await using var pdf = new FileStream(pdfPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var output = new MemoryStream();
            Conversion.SavePng(output, pdf, pageNumber - 1, leaveOpen: false, password: null,
                new RenderOptions { Dpi = dpi, WithAnnotations = true, WithAspectRatio = true });
            return output.ToArray();
        }
        finally
        {
            Gate.Release();
        }
    }
}
