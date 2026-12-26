using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AnaliseDocumentos.Application.Analysis;

namespace AnaliseDocumentos.Application.Audio;

/// <summary>
/// Prepara o texto extraído do PDF para soar natural em voz alta, mesmo com uma voz simples:
/// tira cabeçalho, rodapé, número de página e notas de rodapé; junta linhas e palavras quebradas;
/// escreve por extenso o que a voz lê errado (datas, horas, dinheiro, abreviações, intervalos, links);
/// e divide em partes no fim das frases, mantendo os parágrafos (o serviço de voz faz pausa maior entre eles).
/// Números, porcentagens, ordinais (1º) e siglas (CPF) a própria voz já lê bem em português.
/// A voz do servidor (docker/tts) tem um normalizador próprio, que conhece leis e contratos. Para ela, só a limpeza é
/// feita aqui (<see cref="Tidy"/>): dois preparadores seguidos estragam os números ("R$ 4,7 milhões" virava "4 reais,7 milhões").
/// </summary>
public static partial class AudioText
{
    /// <summary>Separador de parágrafo (o serviço de voz faz uma pausa maior aqui).</summary>
    public const string ParagraphBreak = "\n\n";

    private static readonly string[] Months =
        ["janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    // Abreviação (sem o ponto) → por extenso. O ponto da abreviação não deve virar pausa de fim de frase.
    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.Ordinal)
    {
        ["Sr"] = "senhor", ["Sra"] = "senhora", ["Srs"] = "senhores", ["Sras"] = "senhoras", ["Srta"] = "senhorita",
        ["Dr"] = "doutor", ["Dra"] = "doutora", ["Drs"] = "doutores", ["Dras"] = "doutoras",
        ["Prof"] = "professor", ["Profa"] = "professora", ["Profª"] = "professora",
        ["Exmo"] = "excelentíssimo", ["Exma"] = "excelentíssima", ["Ilmo"] = "ilustríssimo", ["Ilma"] = "ilustríssima",
        ["Art"] = "artigo", ["art"] = "artigo", ["Arts"] = "artigos", ["arts"] = "artigos",
        ["Inc"] = "inciso", ["inc"] = "inciso", ["Cap"] = "capítulo", ["cap"] = "capítulo",
        ["Pág"] = "página", ["pág"] = "página", ["Págs"] = "páginas", ["págs"] = "páginas",
        ["Fl"] = "folha", ["fl"] = "folha", ["Fls"] = "folhas", ["fls"] = "folhas",
        ["Av"] = "avenida", ["av"] = "avenida", ["Obs"] = "observação", ["obs"] = "observação",
        ["Ex"] = "exemplo", ["ex"] = "exemplo", ["aprox"] = "aproximadamente", ["Aprox"] = "aproximadamente",
        ["Tel"] = "telefone", ["tel"] = "telefone", ["Vol"] = "volume", ["vol"] = "volume",
        ["Ref"] = "referência", ["ref"] = "referência", ["Depto"] = "departamento", ["depto"] = "departamento",
    };

    // Abreviações que costumam fechar a frase: o ponto fica se depois vier letra maiúscula ou o fim do texto.
    private static readonly Dictionary<string, string> SentenceEndingAbbreviations = new(StringComparer.Ordinal)
    {
        ["etc"] = "etcétera", ["Ltda"] = "limitada", ["ltda"] = "limitada",
    };

    /// <summary>
    /// Linhas curtas que se repetem no topo ou no pé de muitas páginas (cabeçalho e rodapé corridos, como o nome do
    /// documento ou "Confidencial"). Números são ignorados na comparação ("Página 3" = "Página 7").
    /// </summary>
    public static HashSet<string> RepeatedEdgeLines(IReadOnlyList<string?> pageTexts)
    {
        ArgumentNullException.ThrowIfNull(pageTexts);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var text in pageTexts)
        {
            var lines = Lines(text);
            if (lines.Count == 0)
            {
                continue;
            }

            var edges = new[] { EdgeKey(lines[0]), EdgeKey(lines[^1]) }.Where(k => k.Length > 0).ToHashSet();
            foreach (var key in edges)
            {
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        var minimum = Math.Max(3, (int)Math.Ceiling(pageTexts.Count * 0.3));
        return counts.Where(c => c.Value >= minimum).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Texto de uma página pronto para leitura: usa a estrutura da página quando existe (pula notas de rodapé,
    /// faz pausa depois de títulos), tira número de página e cabeçalho/rodapé repetidos e escreve por extenso o que a voz lê mal.
    /// Com <paramref name="voiceNormalizes"/>, a voz escreve números, datas e siglas por extenso sozinha: aqui vai só a limpeza.
    /// </summary>
    public static string ForPage(string? text, string? blocksJson = null, IReadOnlySet<string>? repeatedLines = null, bool voiceNormalizes = false)
    {
        var blocks = PageBlocks.Parse(blocksJson, null);
        var paragraphs = blocks.Count > 0
            ? blocks.Where(b => b.Role != BlockRole.Footnote).Select(b => b.Text)
            : (text ?? string.Empty).Split(["\n\n", "\r\n\r\n"], StringSplitOptions.None);

        var result = new List<string>();
        foreach (var paragraph in paragraphs)
        {
            var kept = Lines(paragraph).Where(l => !IsPageNumber(l) && !(repeatedLines?.Contains(EdgeKey(l)) ?? false));
            foreach (var piece in SplitBullets(string.Join('\n', kept)))
            {
                foreach (var part in Clean(piece).Split(ParagraphBreak))
                {
                    var clean = voiceNormalizes ? Tidy(part) : Speakable(part);
                    if (clean.Length > 0)
                    {
                        result.Add(EndWithPunctuation(clean));
                    }
                }
            }
        }

        return string.Join(ParagraphBreak, result);
    }

    /// <summary>
    /// Junta palavras quebradas no fim da linha e as linhas do mesmo parágrafo; mantém as quebras de parágrafo.
    /// Linha curta sem pontuação seguida de outra começando com maiúscula (um título, "Cláusula 1") vira parágrafo
    /// próprio, para a voz fazer a pausa em vez de emendar o título na frase seguinte.
    /// </summary>
    public static string Clean(string? pageText)
    {
        if (string.IsNullOrWhiteSpace(pageText))
        {
            return string.Empty;
        }

        var text = HyphenBreak().Replace(pageText.Replace("\r\n", "\n", StringComparison.Ordinal), "$1$2");
        var paragraphs = ParagraphBreakRegex().Replace(text, ParagraphBreak).Split(ParagraphBreak);
        var result = new List<string>();
        foreach (var paragraph in paragraphs)
        {
            var current = new StringBuilder();
            var lines = paragraph.Split('\n').Select(l => Spaces().Replace(l, " ").Trim()).Where(l => l.Length > 0).ToList();
            // Título é bem mais curto que as linhas normais do texto (em colunas estreitas, todas as linhas são curtas).
            var shortLine = lines.Count == 0 ? 0 : Math.Min(60, (int)(lines.Max(l => l.Length) * 0.7));
            for (var i = 0; i < lines.Count; i++)
            {
                current.Append(current.Length > 0 ? " " : string.Empty).Append(lines[i]);
                if (i + 1 < lines.Count && (LooksLikeHeading(lines[i], lines[i + 1], shortLine) || StartsLegalItem(lines[i], lines[i + 1])))
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }

            if (current.Length > 0)
            {
                result.Add(current.ToString());
            }
        }

        return string.Join(ParagraphBreak, result);
    }

    /// <summary>
    /// "II - ninguém será obrigado", "§ 1º", "Art. 6º" em linha nova, depois de uma linha que terminou a frase: cada item
    /// é um parágrafo. No meio da frase ("nos termos do art. 5º,\n§ 2º") a linha continua a anterior.
    /// </summary>
    private static bool StartsLegalItem(string line, string next) =>
        line.Length > 0 && line[^1] is '.' or ';' or ':' && LegalItemStart().IsMatch(next);

    private static bool LooksLikeHeading(string line, string next, int shortLine)
    {
        if (line.Length == 0 || line[^1] is '.' or '!' or '?' or ':' or ';' or ',' or '…' or '-')
        {
            return false;
        }

        var letters = line.Where(char.IsLetter).ToList();
        var allCaps = letters.Count >= 3 && letters.All(char.IsUpper);
        return allCaps || (line.Length <= shortLine && (char.IsUpper(next[0]) || char.IsDigit(next[0])));
    }

    /// <summary>
    /// Limpeza para a voz que tem normalizador próprio: tira links, citações e pontilhados e resolve só o que ele não
    /// conhece (RG, documentos sem pontuação, intervalos "10-20"). Dinheiro, datas, horas, "nº", "art.", "§" e o traço dos
    /// incisos seguem como estão no documento, porque o normalizador precisa deles para ler certo.
    /// </summary>
    public static string Tidy(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        text = CleanMarks(text);
        text = SpellDocumentNumbers(text);
        text = SpeakRanges(text);
        text = ExpandAbbreviations(text, keepArticles: true);
        text = text.Replace("S.A.", "S A", StringComparison.Ordinal);
        text = SoleParagraph().Replace(text, "parágrafo único");
        return Spaces().Replace(text, " ").Trim();
    }

    private static string CleanMarks(string text)
    {
        text = Url().Replace(text, m => "endereço " + m.Groups["host"].Value.TrimEnd('.', ','));
        text = CitationMarks().Replace(text, string.Empty);
        return DotLeaders().Replace(text, " ");
    }

    /// <summary>Documentos (CPF, RG, CNPJ, CEP): dígito a dígito, por grupos. Antes de dinheiro, datas e intervalos.</summary>
    private static string SpellDocumentNumbers(string text)
    {
        text = LabeledDocumentNumber().Replace(text, m => m.Groups["label"].Value + SpellDigits(m.Groups["n"].Value));
        return DocumentNumber().Replace(text, m => SpellDigits(m.Value));
    }

    private static string SpeakRanges(string text) =>
        NumberRange().Replace(text, m =>
        {
            var a = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
            var b = int.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture);
            // Quatro algarismos dos dois lados só é intervalo quando são anos; "3222-4567" é telefone.
            var phone = m.Groups["a"].Length == 4 && m.Groups["b"].Length == 4 && (a is < 1500 or > 2200 || b is < 1500 or > 2200);
            return b > a && !phone ? $"{m.Groups["a"].Value} a {m.Groups["b"].Value}" : m.Value;
        });

    private static string ExpandAbbreviations(string text, bool keepArticles) =>
        Abbreviation().Replace(text, m =>
        {
            var word = m.Groups["w"].Value;
            if (keepArticles && word is ("art" or "Art" or "arts" or "Arts"))
            {
                return m.Value; // "art. 487, I" só vira "inciso primeiro" se o normalizador enxergar o "art."
            }

            if (Abbreviations.TryGetValue(word, out var full))
            {
                return full;
            }

            if (SentenceEndingAbbreviations.TryGetValue(word, out full))
            {
                var rest = text.AsSpan(m.Index + m.Length).TrimStart();
                return rest.IsEmpty || char.IsUpper(rest[0]) ? full + "." : full;
            }

            return m.Value;
        });

    /// <summary>Escreve por extenso o que a voz lê mal: dinheiro, datas, horas, intervalos, abreviações, links e sinais.</summary>
    public static string Speakable(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        text = CleanMarks(text);
        text = SpellDocumentNumbers(text);
        text = Money().Replace(text, SpeakMoney);
        text = Date().Replace(text, SpeakDate);
        text = Time().Replace(text, m =>
            m.Groups["m"].Success && m.Groups["m"].Value != "00"
                ? $"{int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture)} horas e {int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture)} minutos"
                : $"{int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture)} horas");
        text = NumberSign().Replace(text, "número ");
        text = PageAbbreviation().Replace(text, m => (m.Groups[1].Value == "pp" ? "páginas " : "página "));
        text = SpeakRanges(text);
        text = ExpandAbbreviations(text, keepArticles: false);
        text = text.Replace("S.A.", "S A", StringComparison.Ordinal).Replace("§§", "parágrafos", StringComparison.Ordinal)
            .Replace("§", "parágrafo ", StringComparison.Ordinal);
        text = Dashes().Replace(text, ", ");
        text = Spaces().Replace(text, " ");
        return text.Trim();
    }

    /// <summary>Divide em partes de até <paramref name="maxChars"/>, cortando entre frases (ou entre palavras, se uma frase for enorme).
    /// Parágrafos dentro da mesma parte continuam separados por <see cref="ParagraphBreak"/>.</summary>
    public static IEnumerable<string> Split(string text, int maxChars)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, 100);
        // Um valor, um artigo ou uma data nunca é cortado ao meio: "art. | 5º" e "R$ 4,7 | milhões" mudariam a leitura.
        text = Inseparable().Replace(text, m => m.Value.Replace(' ', Glue));
        return SplitGlued(text, maxChars).Select(part => part.Replace(Glue, ' '));
    }

    private const char Glue = '\uE000';

    private static IEnumerable<string> SplitGlued(string text, int maxChars)
    {
        var current = new StringBuilder();
        foreach (var paragraph in text.Split(ParagraphBreak, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var startOfParagraph = true;
            foreach (var piece in Sentences(paragraph).SelectMany(s => Pieces(s, maxChars)))
            {
                var separator = current.Length == 0 ? string.Empty : startOfParagraph ? ParagraphBreak : " ";
                if (current.Length > 0 && current.Length + separator.Length + piece.Length > maxChars)
                {
                    yield return current.ToString();
                    current.Clear();
                    separator = string.Empty;
                }

                current.Append(separator).Append(piece);
                startOfParagraph = false;
            }
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    private static string SpeakMoney(Match m)
    {
        var unit = m.Groups["cur"].Value switch
        {
            "US$" => ("dólar", "dólares"),
            "€" => ("euro", "euros"),
            _ => ("real", "reais"),
        };
        if (m.Groups["scale"].Success)
        {
            // "R$ 4,7 milhões" → "4,7 milhões de reais"; "R$ 940 mil" → "940 mil reais".
            var number = m.Groups["int"].Value + (m.Groups["cents"].Success ? "," + m.Groups["cents"].Value : string.Empty);
            var scale = m.Groups["scale"].Value switch { "mi" => "milhões", "bi" => "bilhões", "tri" => "trilhões", var w => w };
            return scale == "mil" ? $"{number} mil {unit.Item2}" : $"{number} {scale} de {unit.Item2}";
        }

        var whole = m.Groups["int"].Value.Replace(".", string.Empty, StringComparison.Ordinal);
        if (m.Groups["cents"].Length > 2 || !long.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return m.Value; // "R$ 0,385" ou um código enorme depois do cifrão: melhor não mexer do que mudar o valor
        }

        var cents = m.Groups["cents"].Success ? int.Parse(m.Groups["cents"].Value.PadRight(2, '0'), CultureInfo.InvariantCulture) : 0;
        var words = new List<string>();
        if (value > 0 || cents == 0)
        {
            // "1.000.000 de reais": milhão/bilhão redondo pede "de".
            var de = value >= 1_000_000 && value % 1_000_000 == 0 ? " de" : string.Empty;
            words.Add($"{value}{de} {(value == 1 ? unit.Item1 : unit.Item2)}");
        }

        if (cents > 0)
        {
            words.Add($"{cents} {(cents == 1 ? "centavo" : "centavos")}");
        }

        return string.Join(" e ", words);
    }

    private static string SpeakDate(Match m)
    {
        var day = int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
        var month = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
        if (day is < 1 or > 31 || month is < 1 or > 12)
        {
            return m.Value;
        }

        var year = m.Groups["y"].Value;
        if (year.Length == 2)
        {
            year = (int.Parse(year, CultureInfo.InvariantCulture) < 50 ? "20" : "19") + year;
        }

        return $"{(day == 1 ? "primeiro" : day.ToString(CultureInfo.InvariantCulture))} de {Months[month - 1]} de {year}";
    }

    private static List<string> Lines(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private static string EdgeKey(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length is 0 or > 80)
        {
            return string.Empty;
        }

        return Digits().Replace(trimmed.ToUpperInvariant(), "#");
    }

    private static bool IsPageNumber(string line) => PageNumberLine().IsMatch(line);

    /// <summary>Cada item de lista vira um parágrafo (pausa entre os itens).</summary>
    private static IEnumerable<string> SplitBullets(string text) =>
        BulletStart().Split(text).Where(p => !string.IsNullOrWhiteSpace(p));

    private static string EndWithPunctuation(string text) =>
        text[^1] is '.' or '!' or '?' or ':' or ';' or '…' or ',' ? text : text + ".";

    private static IEnumerable<string> Sentences(string paragraph)
    {
        var start = 0;
        foreach (Match m in SentenceEnd().Matches(paragraph))
        {
            var end = m.Index + m.Length;
            if (EndsWithAbbreviation(paragraph.AsSpan(start, m.Index - start)))
            {
                continue; // "o Sr. Silva": o ponto é da abreviação
            }

            yield return paragraph[start..end].Trim();
            start = end;
        }

        if (start < paragraph.Length)
        {
            var rest = paragraph[start..].Trim();
            if (rest.Length > 0)
            {
                yield return rest;
            }
        }
    }

    private static bool EndsWithAbbreviation(ReadOnlySpan<char> text)
    {
        var i = text.Length;
        while (i > 0 && (char.IsLetter(text[i - 1]) || text[i - 1] == 'ª'))
        {
            i--;
        }

        return i < text.Length && Abbreviations.ContainsKey(text[i..].ToString());
    }

    /// <summary>Frase maior que o limite: corta entre palavras.</summary>
    private static IEnumerable<string> Pieces(string sentence, int maxChars)
    {
        if (sentence.Length <= maxChars)
        {
            yield return sentence;
            yield break;
        }

        var current = new StringBuilder();
        foreach (var word in sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = word.Length > maxChars ? word[..maxChars] : word;
            if (current.Length > 0 && current.Length + 1 + w.Length > maxChars)
            {
                yield return current.ToString();
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(w);
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    // "infor-\nmação" → "informação" (só letra minúscula depois da quebra, para não juntar "Rio-\nSão Paulo").
    [GeneratedRegex(@"(\p{L})-[ \t]*\r?\n[ \t]*(\p{Ll})")]
    private static partial Regex HyphenBreak();

    [GeneratedRegex(@"[ \t]*\r?\n[ \t]*\r?\n\s*")]
    private static partial Regex ParagraphBreakRegex();

    [GeneratedRegex(@"[ \t ]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[.!?…]+[""'”’)\]]*(?=\s|$)")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"^(?:(?:[IVXLC]{1,8}|[A-Z])\s?[-–—]\s|[A-Za-z]\)\s|§|Art\.\s?\d|Parágrafo único)")]
    private static partial Regex LegalItemStart();

    [GeneratedRegex(@"§\s?único", RegexOptions.IgnoreCase)]
    private static partial Regex SoleParagraph();

    // Trechos que não podem ser separados na divisão em partes: valor, artigo/lei/inciso com o número, data, prazo.
    [GeneratedRegex(@"(?:R\$|US\$|€) \d[\d.,]*(?: (?:mil|milh(?:ão|ões)|bilh(?:ão|ões)|trilh(?:ão|ões)|mi|bi|tri)\b)?"
        + @"|(?:\b(?:arts?\.|artigos?|incisos?|inc\.|cláusulas?|parágrafos?|lei|decreto|portaria|resolução|súmula|processo|cpf|cnpj|rg|cep)|§§?)(?: complementar)?(?: (?:n\.?[º°]|número))? [\dIVXLC][^\s,]*(?:, (?:[IVXLC]+\b|(?:inciso|parágrafo|§) ?[\dIVXLC][^\s,]*))*"
        + @"|\b(?:n\.?[º°]|número) \d[^\s]*"
        + @"|\b\d{1,2}º? de (?:janeiro|fevereiro|março|abril|maio|junho|julho|agosto|setembro|outubro|novembro|dezembro)(?: de \d{4})?"
        + @"|\b\d[\d.,]*(?: \([^()\d]{2,80}\))?(?: (?:mil|milh(?:ão|ões)|bilh(?:ão|ões)))?(?: de)? (?:reais|centavos|dólares|euros|por cento|%|dias|meses|anos|horas|minutos|parcelas)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Inseparable();

    // "12", "- 12 -", "Página 3", "pág. 3 de 10", "3/10".
    [GeneratedRegex(@"^\s*[-–—]?\s*((p[áa]g(ina)?\.?|p\.)\s*)?\d{1,4}(\s*(de|/)\s*\d{1,4})?\s*[-–—]?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PageNumberLine();

    [GeneratedRegex(@"(?:^|\n)[ \t]*[•▪◦●■►▸➢✓\-–*][ \t]+")]
    private static partial Regex BulletStart();

    [GeneratedRegex(@"https?://(?:www\.)?(?<host>[^/\s]+)[^\s]*|www\.(?<host>[^/\s]+)[^\s]*", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    // Referências numéricas como [12] ou [3, 4] (a voz leria "doze" no meio da frase).
    [GeneratedRegex(@"\s?\[\d+(?:\s*[,–-]\s*\d+)*\]")]
    private static partial Regex CitationMarks();

    // Pontilhado de sumário: "Introdução ........ 5".
    /// <summary>
    /// Número de documento lido como números grandes ("493 milhões...") soa errado. Lê dígito a dígito, com pausa entre
    /// os grupos: "493.824.838-70" vira "4 9 3, 8 2 4, 8 3 8, traço 7 0".
    /// </summary>
    internal static string SpellDigits(string value)
    {
        var builder = new StringBuilder();
        foreach (var c in value)
        {
            var piece = c switch
            {
                >= '0' and <= '9' => builder.Length == 0 || builder[^1] == ' ' ? c.ToString() : " " + c,
                'x' or 'X' => " xis",
                '.' or ' ' => ",",
                '-' => ", traço",
                '/' => ", barra",
                _ => string.Empty,
            };
            builder.Append(piece);
        }

        return builder.ToString().Trim().Replace(",,", ",", StringComparison.Ordinal);
    }

    // CPF 000.000.000-00, CNPJ 00.000.000/0000-00, RG 00.000.000-0 (ou -X), CEP 00000-000.
    [GeneratedRegex(@"(?<![\d.,/-])(?:\d{2,3}(?:\.\d{3}){2}(?:/\d{4})?-[\dXx]{1,2}|\d{1,2}\.\d{3}\.\d{3}-[\dXx]|\d{5}-\d{3})(?![\d.,/-]\d|\d)")]
    private static partial Regex DocumentNumber();

    // "CPF 49382483870", "RG nº 549555112": só dígitos, logo depois do nome do documento.
    [GeneratedRegex(@"(?<label>\b(?:CPF|CNPJ|RG|CEP|PIS|NIS|CNH|RENAVAM|matr[íi]cula)(?:\s*(?:n[º°.]|número))?\s*:?\s*)(?<n>\d{5,14})(?![.,/-]?\d)", RegexOptions.IgnoreCase)]
    private static partial Regex LabeledDocumentNumber();

    [GeneratedRegex(@"\.{4,}|(?:\. ){3,}")]
    private static partial Regex DotLeaders();

    [GeneratedRegex(@"(?<cur>R\$|US\$|€)\s?(?<int>\d{1,3}(?:\.\d{3})+|\d+)(?:,(?<cents>\d+))?(?:\s(?<scale>mil|milhão|milhões|bilhão|bilhões|trilhão|trilhões|mi|bi|tri)\b)?(?!\d)")]
    private static partial Regex Money();

    [GeneratedRegex(@"\b(?<d>\d{1,2})/(?<m>\d{1,2})/(?<y>\d{4}|\d{2})\b")]
    private static partial Regex Date();

    [GeneratedRegex(@"\b(?<h>[01]?\d|2[0-3])h(?<m>[0-5]\d)?(?:min)?\b")]
    private static partial Regex Time();

    [GeneratedRegex(@"\b[nN](?:\.\s?)?[º°]\.?\s?(?=\d)")]
    private static partial Regex NumberSign();

    [GeneratedRegex(@"\b(pp?)\.\s?(?=\d)")]
    private static partial Regex PageAbbreviation();

    // "10-20" → "10 a 20" (só números curtos, e o segundo maior: não mexe em CEP, telefone, código).
    [GeneratedRegex(@"(?<![\d,/-]|\d\.)(?<a>\d{1,4})\s?[-–]\s?(?<b>\d{1,4})(?![\d,/-]|\.\d)")]
    private static partial Regex NumberRange();

    [GeneratedRegex(@"(?<![\p{L}.])(?<w>\p{L}{1,6}ª?)\.(?!\w)")]
    private static partial Regex Abbreviation();

    [GeneratedRegex(@"\s*[—–]\s+|\s+[—–]\s*|\s+-\s+")]
    private static partial Regex Dashes();
}
