using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnaliseDocumentos.Application.Analysis;

/// <summary>Papel de um bloco de texto na página.</summary>
public enum BlockRole
{
    Heading1,
    Heading2,
    Heading3,
    Paragraph,
    ListItem,
    Footnote,
    Caption,
}

/// <summary>Bloco de texto da página, na ordem de leitura.</summary>
public sealed record PageBlock(BlockRole Role, string Text);

/// <summary>Serialização compacta dos blocos guardados em DocumentPage.BlocksJson.</summary>
public static class PageBlocks
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string Serialize(IReadOnlyList<PageBlock> blocks) => JsonSerializer.Serialize(blocks, Options);

    public static IReadOnlyList<PageBlock> Parse(string? json, string? fallbackText)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var blocks = JsonSerializer.Deserialize<List<PageBlock>>(json, Options);
                if (blocks is { Count: > 0 })
                {
                    return blocks;
                }
            }
            catch (JsonException)
            {
                // Estrutura inválida: cai para o texto corrido.
            }
        }

        if (string.IsNullOrWhiteSpace(fallbackText))
        {
            return [];
        }

        return fallbackText.Split(["\n\n", "\r\n\r\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => new PageBlock(BlockRole.Paragraph, p))
            .ToList();
    }

    public static bool IsHeading(this BlockRole role) => role is BlockRole.Heading1 or BlockRole.Heading2 or BlockRole.Heading3;

    public static int HeadingLevel(this BlockRole role) => role switch
    {
        BlockRole.Heading1 => 1,
        BlockRole.Heading2 => 2,
        BlockRole.Heading3 => 3,
        _ => 0,
    };
}
