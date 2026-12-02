using System.Text;
using System.Text.RegularExpressions;
using AnaliseDocumentos.Application.Export;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace AnaliseDocumentos.Infrastructure.Export;

/// <summary>
/// PDF de texto (A4) gerado com o PdfPig, sem navegador nem serviço externo. Entende o Markdown que a IA produz:
/// títulos, listas, citações, tabelas (linhas com colunas separadas) e negrito (removido). A fonte Liberation Sans
/// (licença SIL OFL, embutida no PDF) cobre o português; caracteres que ela não tem (ex.: emoji) viram "?".
/// </summary>
public sealed partial class PdfExporter : IPdfExporter
{
    private const double Margin = 56;
    private const double BodySize = 10.5;

    private static readonly Lazy<byte[]> RegularFont = new(() => LoadFont("LiberationSans-Regular.ttf"));
    private static readonly Lazy<byte[]> BoldFont = new(() => LoadFont("LiberationSans-Bold.ttf"));

    public byte[] Render(string title, string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var builder = new PdfDocumentBuilder();
        builder.DocumentInformation.Title = Clean(title);
        builder.DocumentInformation.Producer = "Plataforma de Análise de Documentos";
        var regular = builder.AddTrueTypeFont(RegularFont.Value);
        var bold = builder.AddTrueTypeFont(BoldFont.Value);
        var writer = new Writer(builder, regular, bold);

        var inTable = false;
        foreach (var raw in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith('|'))
            {
                if (TableSeparator().IsMatch(line))
                {
                    continue;
                }

                var cells = line.Trim('|').Split('|').Select(c => Inline(c.Trim())).ToList();
                writer.Paragraph(string.Join("  |  ", cells), BodySize, !inTable, indent: 8);
                inTable = true;
                continue;
            }

            inTable = false;
            if (string.IsNullOrWhiteSpace(line))
            {
                writer.Space(BodySize * 0.6);
            }
            else if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                writer.Paragraph(Inline(line[2..]), 17, true, before: 6);
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                writer.Paragraph(Inline(line[3..]), 13.5, true, before: 8);
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal) || line.StartsWith("#### ", StringComparison.Ordinal))
            {
                writer.Paragraph(Inline(line.TrimStart('#').Trim()), 11.5, true, before: 6);
            }
            else if (line.StartsWith("> ", StringComparison.Ordinal))
            {
                writer.Paragraph(Inline(line[2..]), BodySize, false, indent: 14);
            }
            else if (ListItem().Match(line) is { Success: true } m)
            {
                var depth = m.Groups[1].Value.Length / 2;
                var marker = m.Groups[2].Value is "-" or "*" or "+" ? "•" : m.Groups[2].Value;
                writer.Paragraph(Inline(m.Groups[3].Value), BodySize, false, indent: 12 + (depth * 12), bullet: marker);
            }
            else if (line.Trim() is "---" or "***")
            {
                writer.Space(BodySize);
            }
            else
            {
                writer.Paragraph(Inline(line.Trim()), BodySize, false);
            }
        }

        return builder.Build();
    }

    /// <summary>Tira marcações de ênfase e código e troca símbolos fora da tabela de caracteres da fonte.</summary>
    internal static string Inline(string text) => Clean(Emphasis().Replace(text, "$2").Replace("`", string.Empty, StringComparison.Ordinal));

    internal static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            sb.Append(ch switch
            {
                '\t' => ' ',
                _ when char.IsSurrogate(ch) => '?',
                _ when ch < 32 => ' ',
                _ => ch,
            });
        }

        return sb.ToString();
    }

    private static byte[] LoadFont(string name)
    {
        using var stream = typeof(PdfExporter).Assembly.GetManifestResourceStream("Fonts." + name)
            ?? throw new InvalidOperationException($"Fonte {name} não está embutida no assembly.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    [GeneratedRegex(@"^\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$")]
    private static partial Regex TableSeparator();

    [GeneratedRegex(@"^(\s*)([-*+]|\d+[.)])\s+(.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"(\*\*|__|\*|_)(\S(?:.*?\S)?)\1")]
    private static partial Regex Emphasis();

    private sealed class Writer(PdfDocumentBuilder builder, PdfDocumentBuilder.AddedFont regular, PdfDocumentBuilder.AddedFont bold)
    {
        private readonly Dictionary<(char, bool), bool> supported = [];
        private PdfPageBuilder? page;
        private double y;
        private int pageNumber;

        private const double PageSizeWidth = 595;
        private const double PageSizeHeight = 842;
        private const double Width = PageSizeWidth - (2 * Margin);

        public void Space(double amount)
        {
            EnsurePage();
            y -= amount;
        }

        public void Paragraph(string text, double size, bool isBold, double indent = 0, string? bullet = null, double before = 0)
        {
            EnsurePage();
            var font = isBold ? bold : regular;
            text = Supported(text, font);
            y -= before;
            var lineHeight = size * 1.35;
            var first = true;
            foreach (var line in Wrap(text, size, font, Width - indent))
            {
                if (y - lineHeight < Margin)
                {
                    NewPage();
                }

                y -= lineHeight;
                if (first && bullet is not null)
                {
                    page!.AddText(bullet, size, new PdfPoint(Margin + indent - 10, y), regular);
                }

                if (line.Length > 0)
                {
                    page!.AddText(line, size, new PdfPoint(Margin + indent, y), font);
                }

                first = false;
            }
        }

        /// <summary>Troca por "?" os caracteres que a fonte não tem (o PdfPig recusaria o texto inteiro).</summary>
        private string Supported(string text, PdfDocumentBuilder.AddedFont font)
        {
            EnsurePage();
            var isBold = ReferenceEquals(font, bold);
            var sb = new StringBuilder(text.Length);
            foreach (var ch in text)
            {
                if (!supported.TryGetValue((ch, isBold), out var ok))
                {
                    try
                    {
                        page!.MeasureText(ch.ToString(), 10, new PdfPoint(0, 0), font);
                        ok = true;
                    }
                    catch (InvalidOperationException)
                    {
                        ok = false;
                    }

                    supported[(ch, isBold)] = ok;
                }

                sb.Append(ok ? ch : '?');
            }

            return sb.ToString();
        }

        private IEnumerable<string> Wrap(string text, double size, PdfDocumentBuilder.AddedFont font, double width)
        {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var current = new StringBuilder();
            foreach (var word in words)
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (Measure(candidate, size, font) <= width)
                {
                    current.Clear().Append(candidate);
                    continue;
                }

                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                // Palavra maior que a linha (ex.: URL): quebra por caracteres.
                var piece = word;
                while (Measure(piece, size, font) > width && piece.Length > 1)
                {
                    var cut = piece.Length - 1;
                    while (cut > 1 && Measure(piece[..cut], size, font) > width)
                    {
                        cut--;
                    }

                    yield return piece[..cut];
                    piece = piece[cut..];
                }

                current.Append(piece);
            }

            yield return current.ToString();
        }

        private double Measure(string text, double size, PdfDocumentBuilder.AddedFont font)
        {
            EnsurePage();
            var letters = page!.MeasureText(text, size, new PdfPoint(0, 0), font);
            return letters.Count == 0 ? 0 : letters.Max(l => l.EndBaseLine.X);
        }

        private void EnsurePage()
        {
            if (page is null)
            {
                NewPage();
            }
        }

        private void NewPage()
        {
            page = builder.AddPage(PageSizeWidth, PageSizeHeight);
            pageNumber++;
            page.AddText($"{pageNumber}", 8, new PdfPoint(PageSizeWidth - Margin, Margin / 2), regular);
            y = PageSizeHeight - Margin;
        }
    }
}
