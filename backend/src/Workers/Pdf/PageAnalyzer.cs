using System.Text.RegularExpressions;
using AnaliseDocumentos.Application.Analysis;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace AnaliseDocumentos.Workers.Pdf;

/// <summary>O que foi lido de uma página com texto selecionável.</summary>
public sealed record PageContent(string Text, IReadOnlyList<PageBlock> Blocks, int ImageCount, int VectorPathCount, double ImageAreaRatio);

/// <summary>
/// Lê uma página com o PdfPig: texto na ordem de leitura, blocos com papel (título, parágrafo, nota de rodapé...)
/// deduzido pelo tamanho e posição da fonte, e indícios de conteúdo visual (imagens e traços vetoriais).
/// </summary>
public static partial class PageAnalyzer
{
    public static PageContent Analyze(Page page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var text = ContentOrderTextExtractor.GetText(page);
        var blocks = ExtractBlocks(page);

        var pageArea = Math.Max(1, page.Width * page.Height);
        var images = page.GetImages().ToList();
        var imageArea = images.Sum(i => Math.Abs(i.BoundingBox.Width * i.BoundingBox.Height));
        var paths = SafePathCount(page);

        return new PageContent(text, blocks, images.Count, paths, Math.Min(1, imageArea / pageArea));
    }

    /// <summary>
    /// Página precisa de análise visual quando tem imagem relevante (mais de 4% da página), muitos traços
    /// vetoriais (gráfico, tabela ou diagrama desenhado) ou é digitalizada.
    /// </summary>
    public static bool NeedsVisualAnalysis(int imageCount, int vectorPathCount, double imageAreaRatio, bool scanned) =>
        scanned || (imageCount > 0 && imageAreaRatio >= 0.04) || vectorPathCount >= 25;

    private static int SafePathCount(Page page)
    {
        try
        {
            return page.Paths.Count;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return 0;
        }
    }

    private static List<PageBlock> ExtractBlocks(Page page)
    {
        var letters = page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
        if (letters.Count == 0)
        {
            return [];
        }

        var words = NearestNeighbourWordExtractor.Instance.GetWords(page.Letters).ToList();
        var textBlocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
        var ordered = UnsupervisedReadingOrderDetector.Instance.Get(textBlocks).OrderBy(b => b.ReadingOrder).ToList();

        var bodySize = Median(letters.Select(l => l.PointSize));
        var result = new List<PageBlock>(ordered.Count);
        foreach (var block in ordered)
        {
            var blockText = Normalize(block.Text);
            if (blockText.Length == 0)
            {
                continue;
            }

            var blockLetters = block.TextLines.SelectMany(l => l.Words).SelectMany(w => w.Letters).ToList();
            var size = blockLetters.Count == 0 ? bodySize : Median(blockLetters.Select(l => l.PointSize));
            var bold = blockLetters.Count > 0 && blockLetters.Count(IsBold) > blockLetters.Count * 0.6;
            var bottom = block.BoundingBox.Top < page.Height * 0.14;
            result.Add(new PageBlock(Classify(blockText, size, bodySize, bold, bottom, block.TextLines.Count), blockText));
        }

        return result;
    }

    private static BlockRole Classify(string text, double size, double body, bool bold, bool atBottom, int lines)
    {
        var shortText = text.Length <= 160 && lines <= 3;
        if (shortText && size >= body * 1.6)
        {
            return BlockRole.Heading1;
        }

        if (shortText && size >= body * 1.25)
        {
            return BlockRole.Heading2;
        }

        if (shortText && bold && !text.EndsWith('.') && text.Length <= 120)
        {
            return BlockRole.Heading3;
        }

        if (atBottom && size < body * 0.95 && (FootnoteStart().IsMatch(text) || size < body * 0.85))
        {
            return BlockRole.Footnote;
        }

        if (CaptionStart().IsMatch(text))
        {
            return BlockRole.Caption;
        }

        return ListStart().IsMatch(text) ? BlockRole.ListItem : BlockRole.Paragraph;
    }

    private static bool IsBold(Letter letter)
    {
        var font = letter.FontName ?? string.Empty;
        return font.Contains("Bold", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Black", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Heavy", StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string text) => Whitespace().Replace(text.Replace('\n', ' ').Replace('\r', ' '), " ").Trim();

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Where(v => v > 0).Order().ToList();
        return sorted.Count == 0 ? 10 : sorted[sorted.Count / 2];
    }

    [GeneratedRegex(@"^\s*(\d{1,3}|[*†‡¹²³⁴⁵⁶⁷⁸⁹])\s")]
    private static partial Regex FootnoteStart();

    [GeneratedRegex(@"^\s*(Figura|Gráfico|Grafico|Tabela|Quadro|Fonte|Imagem|Diagrama|Fluxograma)\s*\d*\s*[:.–-]", RegexOptions.IgnoreCase)]
    private static partial Regex CaptionStart();

    [GeneratedRegex(@"^\s*([•·▪◦–-]|\d{1,2}[.)]|[a-z][.)])\s+")]
    private static partial Regex ListStart();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
