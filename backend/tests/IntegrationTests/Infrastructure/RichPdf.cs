// Testes rodam em Linux (CI) ou nas máquinas de desenvolvimento; o PDFium suporta as três plataformas.
#pragma warning disable CA1416
using System.Globalization;
using System.IO.Compression;
using System.Text;
using SkiaSharp;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>Elemento de uma página de teste.</summary>
internal abstract record PdfItem;

internal sealed record Heading(string Text) : PdfItem;

internal sealed record Paragraph(string Text) : PdfItem;

/// <summary>Tabela desenhada com linhas (traços vetoriais) e texto nas células.</summary>
internal sealed record DrawnTable(IReadOnlyList<IReadOnlyList<string>> Rows) : PdfItem;

/// <summary>Página "digitalizada": só uma imagem com o texto desenhado (sem texto selecionável).</summary>
internal sealed record ScannedText(IReadOnlyList<string> Lines) : PdfItem;

/// <summary>Gera PDFs com títulos, parágrafos, tabelas desenhadas e páginas escaneadas (imagem), para os testes da fase 3.</summary>
internal static class RichPdf
{
    public static byte[] Create(params PdfItem[][] pages)
    {
        var objects = new List<byte[]>
        {
            Latin("<< /Type /Catalog /Pages 2 0 R >>"),
            Array.Empty<byte>(),
            Latin("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Latin("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
        };
        var kids = new List<int>();

        foreach (var items in pages)
        {
            var content = new StringBuilder();
            var images = new List<int>();
            var y = 740.0;
            foreach (var item in items)
            {
                switch (item)
                {
                    case Heading h:
                        content.Append(CultureInfo.InvariantCulture, $"BT /F2 22 Tf 72 {y:0} Td ({Escape(h.Text)}) Tj ET\n");
                        y -= 40;
                        break;
                    case Paragraph p:
                        foreach (var line in Wrap(p.Text, 85))
                        {
                            content.Append(CultureInfo.InvariantCulture, $"BT /F1 11 Tf 72 {y:0} Td ({Escape(line)}) Tj ET\n");
                            y -= 15;
                        }

                        y -= 12;
                        break;
                    case DrawnTable t:
                        var cols = t.Rows.Max(r => r.Count);
                        const double cellW = 110, cellH = 22;
                        var top = y;
                        for (var r = 0; r <= t.Rows.Count; r++)
                        {
                            content.Append(CultureInfo.InvariantCulture, $"72 {top - (r * cellH):0.##} m {72 + (cols * cellW):0.##} {top - (r * cellH):0.##} l S\n");
                        }

                        for (var c = 0; c <= cols; c++)
                        {
                            content.Append(CultureInfo.InvariantCulture, $"{72 + (c * cellW):0.##} {top:0.##} m {72 + (c * cellW):0.##} {top - (t.Rows.Count * cellH):0.##} l S\n");
                        }

                        // Marcas de grade extras: tabelas reais têm muitos traços.
                        for (var i = 0; i < 20; i++)
                        {
                            content.Append(CultureInfo.InvariantCulture, $"72 {top + 4 + (i * 0.1):0.##} m 73 {top + 4 + (i * 0.1):0.##} l S\n");
                        }

                        for (var r = 0; r < t.Rows.Count; r++)
                        {
                            for (var c = 0; c < t.Rows[r].Count; c++)
                            {
                                content.Append(CultureInfo.InvariantCulture, $"BT /F1 10 Tf {78 + (c * cellW):0.##} {top - ((r + 1) * cellH) + 7:0.##} Td ({Escape(t.Rows[r][c])}) Tj ET\n");
                            }
                        }

                        y = top - (t.Rows.Count * cellH) - 30;
                        break;
                    case ScannedText s:
                        var (gray, width, height) = RenderGray(s.Lines);
                        var compressed = Deflate(gray);
                        var header = Latin($"<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode /Length {compressed.Length} >>\nstream\n");
                        objects.Add([.. header, .. compressed, .. Latin("\nendstream")]);
                        images.Add(objects.Count);
                        content.Append(CultureInfo.InvariantCulture, $"q 540 0 0 {540.0 * height / width:0.##} 36 {760 - (540.0 * height / width):0.##} cm /Im{images.Count} Do Q\n");
                        break;
                }
            }

            var body = content.ToString();
            objects.Add(Latin($"<< /Length {Encoding.Latin1.GetByteCount(body)} >>\nstream\n{body}\nendstream"));
            var contentId = objects.Count;
            var xobjects = images.Count == 0 ? string.Empty : $" /XObject << {string.Join(' ', images.Select((id, i) => $"/Im{i + 1} {id} 0 R"))} >>";
            objects.Add(Latin($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R >>{xobjects} >> /Contents {contentId} 0 R >>"));
            kids.Add(objects.Count);
        }

        objects[1] = Latin($"<< /Type /Pages /Kids [{string.Join(' ', kids.Select(k => $"{k} 0 R"))}] /Count {kids.Count} >>");

        using var output = new MemoryStream();
        output.Write(Latin("%PDF-1.4\n"));
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            output.Write(Latin($"{i + 1} 0 obj\n"));
            output.Write(objects[i]);
            output.Write(Latin("\nendobj\n"));
        }

        var xref = output.Position;
        var tail = new StringBuilder();
        tail.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            tail.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        tail.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        output.Write(Latin(tail.ToString()));
        return output.ToArray();
    }

    /// <summary>
    /// Imagem em tons de cinza com as linhas de texto, como uma página escaneada: gera um PDF com o texto e o renderiza
    /// com o PDFium (fontes embutidas, não depende das fontes do sistema).
    /// </summary>
    private static (byte[] Pixels, int Width, int Height) RenderGray(IReadOnlyList<string> lines)
    {
        var text = Create([.. lines.Select(l => (PdfItem)new Heading(l))]);
        using var bitmap = PDFtoImage.Conversion.ToImage(text, page: 0, options: new PDFtoImage.RenderOptions { Dpi = 200, BackgroundColor = SKColors.White });
        var gray = new byte[bitmap.Width * bitmap.Height];
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                gray[(y * bitmap.Width) + x] = (byte)((c.Red + c.Green + c.Blue) / 3);
            }
        }

        return (gray, bitmap.Width, bitmap.Height);
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data);
        }

        return output.ToArray();
    }

    private static IEnumerable<string> Wrap(string text, int width)
    {
        var line = new StringBuilder();
        foreach (var word in text.Split(' '))
        {
            if (line.Length > 0 && line.Length + word.Length + 1 > width)
            {
                yield return line.ToString();
                line.Clear();
            }

            line.Append(line.Length > 0 ? " " : string.Empty).Append(word);
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }

    private static byte[] Latin(string value) => Encoding.Latin1.GetBytes(value);

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
}
