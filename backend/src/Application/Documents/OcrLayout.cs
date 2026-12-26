using System.Text.Json;

namespace AnaliseDocumentos.Application.Documents;

/// <summary>Palavra reconhecida pelo OCR. X e W são frações da largura da página (0 a 1).</summary>
public sealed record OcrWord(string Text, double X, double W);

/// <summary>Linha reconhecida pelo OCR. Y e H são frações da altura da página (0 a 1), Y a partir do topo.</summary>
public sealed record OcrLine(double Y, double H, IReadOnlyList<OcrWord> Words);

/// <summary>
/// Posição das palavras de uma página digitalizada, guardada em DocumentPage.OcrLayoutJson. Serve para montar uma
/// camada de texto invisível por cima da imagem, como o PDF faz com páginas de texto, e assim selecionar e destacar.
/// Formato compacto: [[y, h, [[texto, x, w], …]], …] com 4 casas decimais (~20 KB numa página cheia).
/// </summary>
public static class OcrLayout
{
    public static string Serialize(IReadOnlyList<OcrLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var compact = lines.Select(l => new object[]
        {
            Round(l.Y),
            Round(l.H),
            l.Words.Select(w => new object[] { w.Text, Round(w.X), Round(w.W) }).ToArray(),
        });
        return JsonSerializer.Serialize(compact);
    }

    public static IReadOnlyList<OcrLine> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.EnumerateArray().Select(line => new OcrLine(
                line[0].GetDouble(),
                line[1].GetDouble(),
                line[2].EnumerateArray().Select(w => new OcrWord(w[0].GetString() ?? string.Empty, w[1].GetDouble(), w[2].GetDouble())).ToList())).ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IndexOutOfRangeException)
        {
            return [];
        }
    }

    private static double Round(double value) => Math.Round(Math.Clamp(value, 0, 1), 4);
}
