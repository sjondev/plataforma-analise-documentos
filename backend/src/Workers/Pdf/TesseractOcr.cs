using AnaliseDocumentos.Application.Documents;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using AnaliseDocumentos.Application.Analysis;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Workers.Pdf;

public sealed class OcrOptions
{
    public const string Section = "Ocr";

    /// <summary>Executável do Tesseract.</summary>
    [Required]
    public string Command { get; set; } = "tesseract";

    /// <summary>Idiomas do Tesseract (por = português).</summary>
    [Required]
    public string Languages { get; set; } = "por";

    /// <summary>Resolução usada para desenhar a página antes do OCR.</summary>
    [Range(100, 600)]
    public int Dpi { get; set; } = 300;

    [Range(typeof(TimeSpan), "00:00:05", "00:10:00")]
    public TimeSpan PageTimeout { get; set; } = TimeSpan.FromMinutes(2);
}

public sealed record OcrResult(string Text, double Confidence, IReadOnlyList<PageBlock> Blocks, IReadOnlyList<OcrLine> Lines);

/// <summary>Tesseract não está instalado ou não tem o idioma: a página fica com a limitação explicada.</summary>
public sealed class OcrUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// OCR com o Tesseract em português. Chama o executável (não uma biblioteca nativa) para isolar falhas:
/// se ele travar, só aquele processo morre. A saída TSV traz a confiança de cada palavra.
/// </summary>
public sealed class TesseractOcr(IOptions<OcrOptions> options)
{
    public async Task<OcrResult> RecognizeAsync(byte[] png, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(png);
        var o = options.Value;
        var input = Path.Combine(Path.GetTempPath(), $"ocr-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(input, png, ct);
        try
        {
            var start = new ProcessStartInfo(o.Command)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var arg in new[] { input, "stdout", "-l", o.Languages, "--psm", "3", "tsv" })
            {
                start.ArgumentList.Add(arg);
            }

            start.Environment["OMP_THREAD_LIMIT"] = "1";

            Process process;
            try
            {
                process = Process.Start(start) ?? throw new OcrUnavailableException("Não foi possível iniciar o OCR.");
            }
            catch (Win32Exception e)
            {
                throw new OcrUnavailableException("O reconhecimento de texto (Tesseract) não está instalado neste servidor.", e);
            }

            using (process)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(o.PageTimeout);
                var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(entireProcessTree: true);
                    if (ct.IsCancellationRequested)
                    {
                        throw;
                    }

                    throw new TimeoutException("O OCR desta página demorou demais.");
                }

                var error = await stderr;
                if (process.ExitCode != 0)
                {
                    if (error.Contains("Failed loading language", StringComparison.OrdinalIgnoreCase)
                        || error.Contains("Error opening data file", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new OcrUnavailableException("O idioma português do OCR (tesseract-ocr-por) não está instalado neste servidor.");
                    }

                    throw new InvalidOperationException($"Tesseract terminou com erro {process.ExitCode}: {Truncate(error)}");
                }

                return ParseTsv(await stdout);
            }
        }
        finally
        {
            File.Delete(input);
        }
    }

    /// <summary>Monta o texto por parágrafo a partir do TSV (nível 5 = palavra) e calcula a confiança média.</summary>
    public static OcrResult ParseTsv(string tsv)
    {
        ArgumentNullException.ThrowIfNull(tsv);
        var paragraphs = new List<(string Key, List<List<string>> Lines)>();
        var confidences = new List<double>();
        var boxes = new List<(string LineKey, string Word, double Left, double Top, double Width, double Height)>();
        double pageWidth = 0, pageHeight = 0;
        string? lastLineKey = null;

        foreach (var raw in tsv.Split('\n'))
        {
            var cols = raw.TrimEnd('\r').Split('\t');
            if (cols.Length >= 10 && cols[0] == "1")
            {
                // Nível 1 = a página inteira: dá o tamanho da imagem para as posições relativas.
                pageWidth = Number(cols[8]);
                pageHeight = Number(cols[9]);
                continue;
            }

            if (cols.Length < 12 || cols[0] != "5")
            {
                continue;
            }

            var word = cols[11].Trim();
            if (word.Length == 0)
            {
                continue;
            }

            if (double.TryParse(cols[10], NumberStyles.Float, CultureInfo.InvariantCulture, out var conf) && conf >= 0)
            {
                confidences.Add(conf);
            }

            var parKey = $"{cols[2]}-{cols[3]}";
            var lineKey = $"{parKey}-{cols[4]}";
            if (paragraphs.Count == 0 || paragraphs[^1].Key != parKey)
            {
                paragraphs.Add((parKey, []));
                lastLineKey = null;
            }

            var lines = paragraphs[^1].Lines;
            if (lineKey != lastLineKey)
            {
                lines.Add([]);
                lastLineKey = lineKey;
            }

            lines[^1].Add(word);
            boxes.Add((lineKey, word, Number(cols[6]), Number(cols[7]), Number(cols[8]), Number(cols[9])));
        }

        var blocks = paragraphs
            .Select(p => JoinLines(p.Lines))
            .Where(t => t.Length > 0)
            .Select(t => new PageBlock(BlockRole.Paragraph, t))
            .ToList();
        var text = string.Join("\n\n", blocks.Select(b => b.Text));
        return new OcrResult(text, confidences.Count == 0 ? 0 : confidences.Average(), blocks, Layout(boxes, pageWidth, pageHeight));
    }

    /// <summary>Linhas com a posição de cada palavra, em frações da página (0 a 1).</summary>
    private static List<OcrLine> Layout(List<(string LineKey, string Word, double Left, double Top, double Width, double Height)> boxes, double width, double height)
    {
        if (width <= 0 || height <= 0)
        {
            return [];
        }

        return boxes.GroupBy(b => b.LineKey)
            .Select(line =>
            {
                var top = line.Min(b => b.Top);
                var bottom = line.Max(b => b.Top + b.Height);
                return new OcrLine(
                    top / height,
                    (bottom - top) / height,
                    line.OrderBy(b => b.Left).Select(b => new OcrWord(b.Word, b.Left / width, b.Width / width)).ToList());
            })
            .OrderBy(l => l.Y)
            .ToList();
    }

    private static double Number(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>Junta as linhas desfazendo hifenização de fim de linha ("infor-\nmação" vira "informação").</summary>
    private static string JoinLines(List<List<string>> lines)
    {
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            var text = string.Join(' ', line);
            if (sb.Length > 0)
            {
                if (sb[^1] == '-' && sb.Length > 1 && char.IsLetter(sb[^2]))
                {
                    sb.Length--;
                }
                else
                {
                    sb.Append(' ');
                }
            }

            sb.Append(text);
        }

        return sb.ToString().Trim();
    }

    private static string Truncate(string value) => value.Length <= 300 ? value : value[..300];
}
