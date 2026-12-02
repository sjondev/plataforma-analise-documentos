using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnaliseDocumentos.Domain.Analysis;

namespace AnaliseDocumentos.Application.Analysis;

/// <summary>Resposta estruturada da análise visual de uma página (validada contra este esquema).</summary>
public sealed class VisualPageResult
{
    [Description("Elementos visuais relevantes da página, na ordem em que aparecem.")]
    public List<VisualElement> Elements { get; set; } = [];

    [Description("Se a página inteira estiver ilegível, o motivo; senão null.")]
    public string? UnreadableReason { get; set; }
}

public sealed class VisualElement
{
    public ElementKind Kind { get; set; }

    public string? Title { get; set; }

    public string Explanation { get; set; } = string.Empty;

    [Description("Fatos mostrados explicitamente pelo elemento.")]
    public List<string> Facts { get; set; } = [];

    [Description("Interpretações e conclusões (não são fatos do documento).")]
    public List<string> Interpretation { get; set; } = [];

    public bool ApproximateValues { get; set; }

    public bool ContinuesFromPreviousPage { get; set; }

    public ChartData? Chart { get; set; }

    public TableData? Table { get; set; }

    public FormulaData? Formula { get; set; }
}

public sealed class ChartData
{
    public string ChartType { get; set; } = string.Empty;

    public AxisData? XAxis { get; set; }

    public AxisData? YAxis { get; set; }

    public List<SeriesData> Series { get; set; } = [];

    public List<string> Legend { get; set; } = [];

    public List<string> Trends { get; set; } = [];

    public List<string> Comparisons { get; set; } = [];

    public List<string> PeaksAndMinimums { get; set; } = [];

    public List<string> PercentChanges { get; set; } = [];

    public List<string> Inconsistencies { get; set; } = [];
}

public sealed class AxisData
{
    public string? Label { get; set; }

    public string? Unit { get; set; }
}

public sealed class SeriesData
{
    public string Name { get; set; } = string.Empty;

    public List<PointData> Points { get; set; } = [];
}

public sealed class PointData
{
    public string Label { get; set; } = string.Empty;

    [Description("Valor como aparece, ou \"aprox. N\" quando estimado visualmente.")]
    public string Value { get; set; } = string.Empty;
}

public sealed class TableData
{
    public List<string> Headers { get; set; } = [];

    [Description("Linhas com as células como texto; célula vazia é \"\".")]
    public List<List<string>> Rows { get; set; } = [];

    public List<string> Totals { get; set; } = [];

    public List<string> Units { get; set; } = [];

    public List<string> KeyFindings { get; set; } = [];
}

public sealed class FormulaData
{
    public string Latex { get; set; } = string.Empty;

    public List<string> Symbols { get; set; } = [];
}

public static class VisualData
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Resumo textual dos dados estruturados (fatos, interpretações, tabela em Markdown) para busca e chat.</summary>
    public static string Summary(string dataJson)
    {
        VisualElement? e;
        try
        {
            e = JsonSerializer.Deserialize<VisualElement>(dataJson, Json);
        }
        catch (JsonException)
        {
            return string.Empty;
        }

        if (e is null)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        if (e.Facts.Count > 0)
        {
            sb.AppendLine("Fatos mostrados: " + string.Join("; ", e.Facts));
        }

        if (e.Interpretation.Count > 0)
        {
            sb.AppendLine("Interpretação da IA: " + string.Join("; ", e.Interpretation));
        }

        if (e.Table is { Headers.Count: > 0 } t)
        {
            sb.AppendLine("| " + string.Join(" | ", t.Headers) + " |");
            foreach (var row in t.Rows.Take(60))
            {
                sb.AppendLine("| " + string.Join(" | ", row) + " |");
            }
        }

        if (e.Chart is { } c)
        {
            foreach (var s in c.Series.Take(12))
            {
                sb.AppendLine($"Série {s.Name}: " + string.Join(", ", s.Points.Take(40).Select(p => $"{p.Label} = {p.Value}")));
            }
        }

        if (e.Formula is { Latex.Length: > 0 } f)
        {
            sb.AppendLine("Fórmula: " + f.Latex);
        }

        return sb.ToString().Trim();
    }
}
