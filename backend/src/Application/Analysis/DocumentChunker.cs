using System.Text;

namespace AnaliseDocumentos.Application.Analysis;

public sealed record ChunkSourcePage(int Number, string? Text, string? BlocksJson);

public sealed record ChunkDraft(int PageStart, int PageEnd, string? Section, string Text);

/// <summary>
/// Divide o documento em trechos com contexto para a busca do chat (RAG).
/// Cada trecho sabe em que páginas está e em qual capítulo/seção (pelos títulos detectados).
/// Um título novo sempre começa um trecho novo; trechos vizinhos se sobrepõem um pouco para não cortar ideias.
/// </summary>
public static class DocumentChunker
{
    public const int TargetChars = 1400;
    public const int MaxChars = 2200;
    public const int OverlapChars = 220;

    public static IReadOnlyList<ChunkDraft> Chunk(IEnumerable<ChunkSourcePage> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var result = new List<ChunkDraft>();
        var headings = new string?[3];
        var current = new StringBuilder();
        int? start = null;
        var end = 0;
        string? section = null;

        void Flush(bool withOverlap)
        {
            var text = current.ToString().Trim();
            if (text.Length > 0 && start is not null)
            {
                result.Add(new ChunkDraft(start.Value, end, section, text));
            }

            current.Clear();
            start = null;
            if (withOverlap && text.Length > OverlapChars * 2)
            {
                current.Append(Tail(text)).Append('\n');
                start = end;
            }
        }

        foreach (var page in pages.OrderBy(p => p.Number))
        {
            foreach (var block in PageBlocks.Parse(page.BlocksJson, page.Text))
            {
                if (block.Role.IsHeading())
                {
                    Flush(withOverlap: false);
                    var level = block.Role.HeadingLevel();
                    headings[level - 1] = Clip(block.Text, 140);
                    for (var i = level; i < headings.Length; i++)
                    {
                        headings[i] = null;
                    }

                    section = string.Join(" › ", headings.Where(h => h is not null));
                    continue;
                }

                var prefix = block.Role switch
                {
                    BlockRole.Footnote => "Nota de rodapé: ",
                    BlockRole.Caption => "Legenda: ",
                    _ => string.Empty,
                };

                foreach (var piece in SplitLong(prefix + block.Text))
                {
                    if (current.Length > 0 && current.Length + piece.Length > TargetChars)
                    {
                        Flush(withOverlap: true);
                    }

                    start ??= page.Number;
                    end = page.Number;
                    current.Append(piece).Append('\n');
                }
            }
        }

        Flush(withOverlap: false);
        return result;
    }

    /// <summary>Texto usado para gerar o vetor: inclui a seção para dar contexto ao trecho.</summary>
    public static string EmbeddingText(string? section, string text) =>
        string.IsNullOrWhiteSpace(section) ? text : $"{section}\n{text}";

    private static IEnumerable<string> SplitLong(string text)
    {
        if (text.Length <= MaxChars)
        {
            yield return text;
            yield break;
        }

        var sb = new StringBuilder();
        foreach (var sentence in Sentences(text))
        {
            if (sb.Length > 0 && sb.Length + sentence.Length > TargetChars)
            {
                yield return sb.ToString().Trim();
                sb.Clear();
            }

            if (sentence.Length > MaxChars)
            {
                for (var i = 0; i < sentence.Length; i += TargetChars)
                {
                    yield return sentence.Substring(i, Math.Min(TargetChars, sentence.Length - i));
                }

                continue;
            }

            sb.Append(sentence).Append(' ');
        }

        if (sb.Length > 0)
        {
            yield return sb.ToString().Trim();
        }
    }

    private static IEnumerable<string> Sentences(string text)
    {
        var last = 0;
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] is '.' or '!' or '?' or ';' && char.IsWhiteSpace(text[i + 1]))
            {
                yield return text[last..(i + 1)];
                last = i + 2;
            }
        }

        if (last < text.Length)
        {
            yield return text[last..];
        }
    }

    /// <summary>Final do trecho anterior, começando numa fronteira de palavra.</summary>
    private static string Tail(string text)
    {
        var from = text.Length - OverlapChars;
        var space = text.IndexOf(' ', from);
        return space < 0 ? text[from..] : text[(space + 1)..];
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}
