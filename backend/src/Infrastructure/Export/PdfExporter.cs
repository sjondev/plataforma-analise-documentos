using System.Text;
using System.Text.RegularExpressions;
using AnaliseDocumentos.Application.Export;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace AnaliseDocumentos.Infrastructure.Export;

/// <summary>
/// PDF de texto (A4) gerado com o PdfPig, sem navegador nem serviço externo. Entende o Markdown que a IA produz:
/// títulos, listas, citações, tabelas (desenhadas em grade, com cabeçalho repetido quando a tabela muda de página) e
/// negrito (removido). Fontes embutidas: Liberation Sans (SIL OFL) para o texto e DejaVu Sans (Bitstream Vera) para
/// símbolos que a primeira não tem (✓, ★, ⚠, setas, matemática). Emoji não cabem no PdfPig (caracteres fora do plano
/// básico): os comuns viram o símbolo equivalente (✅ → ✔, 📌 → •) e os demais são omitidos, nunca "?".
/// </summary>
public sealed partial class PdfExporter : IPdfExporter
{
    private const double Margin = 56;
    private const double BodySize = 10.5;

    private static readonly Lazy<byte[]> RegularFont = new(() => LoadFont("LiberationSans-Regular.ttf"));
    private static readonly Lazy<byte[]> BoldFont = new(() => LoadFont("LiberationSans-Bold.ttf"));
    private static readonly Lazy<byte[]> SymbolFont = new(() => LoadFont("DejaVuSans.ttf"));

    public byte[] Render(string title, string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var builder = new PdfDocumentBuilder();
        builder.DocumentInformation.Title = Clean(title);
        builder.DocumentInformation.Producer = "Plataforma de Análise de Documentos";
        var regular = builder.AddTrueTypeFont(RegularFont.Value);
        var bold = builder.AddTrueTypeFont(BoldFont.Value);
        var symbols = builder.AddTrueTypeFont(SymbolFont.Value);
        var writer = new Writer(builder, regular, bold, symbols);

        var table = new List<List<string>>();
        var tableHasHeader = false;
        foreach (var raw in markdown.ReplaceLineEndings("\n").Split('\n').Append(string.Empty))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith('|'))
            {
                if (TableSeparator().IsMatch(line))
                {
                    // A linha "|---|---|" logo depois da primeira diz que a primeira é cabeçalho.
                    tableHasHeader = table.Count == 1;
                    continue;
                }

                table.Add(SplitCells(line).Select(Inline).ToList());
                continue;
            }

            if (table.Count > 0)
            {
                writer.Table(table, tableHasHeader, BodySize);
                table = [];
                tableHasHeader = false;
            }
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
    internal static string Inline(string text) =>
        Clean(Emphasis().Replace(text, "$2").Replace("`", string.Empty, StringComparison.Ordinal).Replace("\\|", "|", StringComparison.Ordinal));

    /// <summary>
    /// Troca tabulação e controles por espaço e emoji pelo símbolo equivalente (ou nada). Seletores de variação e o
    /// junta-emoji (ZWJ) somem. O que sobrar sem glifo em nenhuma das fontes vira "?" na hora de escrever.
    /// </summary>
    internal static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var value = rune.Value;
            if (value is 0xFE0E or 0xFE0F or 0x200D || (value >= 0x1F3FB && value <= 0x1F3FF))
            {
                continue; // variação de estilo, junta-emoji e tons de pele
            }

            if (value == '\t' || value < 32)
            {
                sb.Append(' ');
            }
            else if (EmojiFallback.TryGetValue(value, out var replacement))
            {
                sb.Append(replacement);
            }
            else if (rune.IsBmp)
            {
                sb.Append((char)value);
            }

            // Fora do plano básico e sem equivalente (a maioria dos emoji): omitido.
        }

        return MultipleSpaces().Replace(sb.ToString(), " ");
    }

    /// <summary>Emoji comuns em textos de IA e o símbolo que a fonte de apoio tem.</summary>
    private static readonly Dictionary<int, string> EmojiFallback = new()
    {
        [0x2705] = "✔", [0x274C] = "✘", [0x274E] = "✘", [0x2714] = "✔", [0x2716] = "✘", [0x2611] = "☑",
        [0x26A0] = "⚠", [0x2757] = "!", [0x2753] = "?", [0x2B50] = "★", [0x1F31F] = "★", [0x2728] = "✦",
        [0x1F4CC] = "•", [0x1F4CD] = "•", [0x1F539] = "•", [0x1F538] = "•", [0x1F535] = "●", [0x1F534] = "●",
        [0x1F7E2] = "●", [0x1F7E1] = "●", [0x26AA] = "○", [0x26AB] = "●", [0x1F449] = "→", [0x27A1] = "→",
        [0x2B05] = "←", [0x2B06] = "↑", [0x2B07] = "↓", [0x1F4C8] = "↗", [0x1F4C9] = "↘", [0x1F4A1] = "※",
        [0x1F4DD] = "✎", [0x270F] = "✎", [0x1F4C4] = "▤", [0x1F4CA] = "▥", [0x1F50D] = "⌕", [0x23F0] = "⏰",
        [0x1F44D] = "+", [0x1F44E] = "−", [0x1F6A8] = "⚠", [0x1F6AB] = "⊘", [0x26D4] = "⊘", [0x2139] = "ℹ",
    };

    /// <summary>Colunas de uma linha "| a | b |", aceitando "\\|" dentro da célula.</summary>
    internal static List<string> SplitCells(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal))
        {
            trimmed = trimmed[..^1];
        }

        return CellSplitter().Split(trimmed).Select(c => c.Replace("\\|", "|", StringComparison.Ordinal).Trim()).ToList();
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

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellSplitter();

    [GeneratedRegex(@" {2,}")]
    private static partial Regex MultipleSpaces();

    [GeneratedRegex(@"^(\s*)([-*+]|\d+[.)])\s+(.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"(\*\*|__|\*|_)(\S(?:.*?\S)?)\1")]
    private static partial Regex Emphasis();

    private sealed class Writer(
        PdfDocumentBuilder builder,
        PdfDocumentBuilder.AddedFont regular,
        PdfDocumentBuilder.AddedFont bold,
        PdfDocumentBuilder.AddedFont symbols)
    {
        private const double PageSizeWidth = 595;
        private const double PageSizeHeight = 842;
        private const double Width = PageSizeWidth - (2 * Margin);
        private const double CellPadding = 4;
        private const double MinColumn = 36;

        private readonly Dictionary<(char, PdfDocumentBuilder.AddedFont), bool> supported = [];
        private PdfPageBuilder? page;
        private double y;
        private int pageNumber;

        public void Space(double amount)
        {
            EnsurePage();
            y -= amount;
        }

        public void Paragraph(string text, double size, bool isBold, double indent = 0, string? bullet = null, double before = 0)
        {
            EnsurePage();
            var font = isBold ? bold : regular;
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
                    Draw(bullet, size, Margin + indent - 10, y, regular);
                }

                Draw(line, size, Margin + indent, y, font);
                first = false;
            }
        }

        /// <summary>
        /// Tabela em grade: largura de cada coluna pelo conteúdo (sem passar da página), texto quebrado dentro da
        /// célula, cabeçalho em negrito com fundo cinza e repetido no topo de cada página nova.
        /// </summary>
        public void Table(List<List<string>> rows, bool hasHeader, double size)
        {
            EnsurePage();
            var columns = rows.Max(r => r.Count);
            foreach (var row in rows)
            {
                while (row.Count < columns)
                {
                    row.Add(string.Empty);
                }
            }

            var cellSize = columns > 5 ? size - 1.5 : size;
            var widths = ColumnWidths(rows, hasHeader, columns, cellSize);
            var lineHeight = cellSize * 1.3;
            y -= 4;

            List<string>[] Lines(List<string> row, bool isHeader) =>
                row.Select((cell, c) => Wrap(cell, cellSize, isHeader ? bold : regular, widths[c] - (2 * CellPadding)).ToList()).ToArray();

            var header = hasHeader ? Lines(rows[0], true) : null;
            void DrawRow(List<string>[] cells, bool isHeader)
            {
                var height = (cells.Max(c => c.Count) * lineHeight) + (2 * CellPadding);
                var x = Margin;
                if (isHeader)
                {
                    page!.SetTextAndFillColor(235, 237, 240);
                    page.SetStrokeColor(235, 237, 240);
                    page.DrawRectangle(new PdfPoint(Margin, y - height), widths.Sum(), height, 0.5, fill: true);
                    page.ResetColor();
                }

                page!.SetStrokeColor(150, 155, 165);
                for (var c = 0; c < cells.Length; c++)
                {
                    page.DrawRectangle(new PdfPoint(x, y - height), widths[c], height, 0.5);
                    var lineY = y - CellPadding;
                    foreach (var line in cells[c])
                    {
                        lineY -= lineHeight;
                        Draw(line, cellSize, x + CellPadding, lineY + (lineHeight * 0.25), isHeader ? bold : regular);
                    }

                    x += widths[c];
                }

                page.ResetColor();
                y -= height;
            }

            if (header is not null)
            {
                EnsureSpace(header, lineHeight);
                DrawRow(header, true);
            }

            foreach (var row in rows.Skip(hasHeader ? 1 : 0))
            {
                var cells = Lines(row, false);
                if (!Fits(cells, lineHeight))
                {
                    NewPage();
                    if (header is not null)
                    {
                        DrawRow(header, true);
                    }
                }

                DrawRow(cells, false);
            }

            y -= size * 0.8;
        }

        private bool Fits(List<string>[] cells, double lineHeight) =>
            y - ((cells.Max(c => c.Count) * lineHeight) + (2 * CellPadding)) >= Margin;

        private void EnsureSpace(List<string>[] cells, double lineHeight)
        {
            if (!Fits(cells, lineHeight))
            {
                NewPage();
            }
        }

        /// <summary>
        /// Cada coluna começa na largura da maior palavra e cresce, na proporção do texto que falta, até caber tudo
        /// numa linha ou acabar a página.
        /// </summary>
        private double[] ColumnWidths(List<List<string>> rows, bool hasHeader, int columns, double size)
        {
            var natural = new double[columns];
            var minimum = new double[columns];
            for (var r = 0; r < rows.Count; r++)
            {
                var font = hasHeader && r == 0 ? bold : regular;
                for (var c = 0; c < columns; c++)
                {
                    var text = rows[r][c];
                    natural[c] = Math.Max(natural[c], Measure(text, size, font) + (2 * CellPadding));
                    var longestWord = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Measure(w, size, font)).DefaultIfEmpty(0).Max();
                    minimum[c] = Math.Max(minimum[c], Math.Min(longestWord, Width / 3) + (2 * CellPadding));
                }
            }

            for (var c = 0; c < columns; c++)
            {
                minimum[c] = Math.Max(minimum[c], MinColumn);
                natural[c] = Math.Max(natural[c], minimum[c]);
            }

            if (natural.Sum() <= Width)
            {
                return natural;
            }

            if (minimum.Sum() >= Width)
            {
                return minimum.Select(m => m * Width / minimum.Sum()).ToArray();
            }

            // Colunas curtas (cabem na parte justa da página) ficam inteiras; as longas dividem o resto, na proporção do
            // texto que falta, sem ficar abaixo da maior palavra.
            var widths = (double[])natural.Clone();
            var flexible = Enumerable.Range(0, columns).ToHashSet();
            while (true)
            {
                var fixedWidth = Enumerable.Range(0, columns).Where(c => !flexible.Contains(c)).Sum(c => widths[c]);
                var share = (Width - fixedWidth) / Math.Max(1, flexible.Count);
                var shortOnes = flexible.Where(c => natural[c] <= share).ToList();
                if (shortOnes.Count == 0 || shortOnes.Count == flexible.Count)
                {
                    break;
                }

                flexible.ExceptWith(shortOnes);
            }

            var remaining = Width - Enumerable.Range(0, columns).Where(c => !flexible.Contains(c)).Sum(c => widths[c]);
            var minFlexible = flexible.Sum(c => minimum[c]);
            if (remaining <= minFlexible)
            {
                return minimum.Select(m => m * Width / minimum.Sum()).ToArray();
            }

            var wanted = flexible.ToDictionary(c => c, c => natural[c] - minimum[c]);
            var totalWanted = wanted.Values.Sum();
            foreach (var c in flexible)
            {
                widths[c] = minimum[c] + ((remaining - minFlexible) * (totalWanted == 0 ? 1.0 / flexible.Count : wanted[c] / totalWanted));
            }

            return widths;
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

        /// <summary>Escreve a linha em trechos: cada caractere na fonte principal ou, se ela não tiver, na de símbolos.</summary>
        private void Draw(string text, double size, double x, double baseline, PdfDocumentBuilder.AddedFont font)
        {
            foreach (var (run, runFont) in Runs(text, font))
            {
                page!.AddText(run, size, new PdfPoint(x, baseline), runFont);
                x += RunWidth(run, size, runFont);
            }
        }

        private double Measure(string text, double size, PdfDocumentBuilder.AddedFont font) =>
            Runs(text, font).Sum(r => RunWidth(r.Text, size, r.Font));

        private double RunWidth(string text, double size, PdfDocumentBuilder.AddedFont font)
        {
            EnsurePage();
            var letters = page!.MeasureText(text, size, new PdfPoint(0, 0), font);
            return letters.Count == 0 ? 0 : letters.Max(l => l.EndBaseLine.X);
        }

        private List<(string Text, PdfDocumentBuilder.AddedFont Font)> Runs(string text, PdfDocumentBuilder.AddedFont font)
        {
            var runs = new List<(string, PdfDocumentBuilder.AddedFont)>();
            var current = new StringBuilder();
            PdfDocumentBuilder.AddedFont? currentFont = null;
            foreach (var original in text)
            {
                var ch = original;
                var chosen = Has(ch, font) ? font : Has(ch, symbols) ? symbols : null;
                if (chosen is null)
                {
                    ch = '?';
                    chosen = font;
                }

                if (currentFont is not null && !ReferenceEquals(chosen, currentFont))
                {
                    runs.Add((current.ToString(), currentFont));
                    current.Clear();
                }

                currentFont = chosen;
                current.Append(ch);
            }

            if (current.Length > 0)
            {
                runs.Add((current.ToString(), currentFont!));
            }

            return runs;
        }

        /// <summary>A fonte tem o caractere? (o PdfPig recusa o texto inteiro se faltar um).</summary>
        private bool Has(char ch, PdfDocumentBuilder.AddedFont font)
        {
            if (!supported.TryGetValue((ch, font), out var ok))
            {
                EnsurePage();
                try
                {
                    page!.MeasureText(ch.ToString(), 10, new PdfPoint(0, 0), font);
                    ok = true;
                }
                catch (InvalidOperationException)
                {
                    ok = false;
                }

                supported[(ch, font)] = ok;
            }

            return ok;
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
