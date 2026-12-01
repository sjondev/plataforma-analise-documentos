using System.ComponentModel.DataAnnotations;

namespace AnaliseDocumentos.Application.Documents;

public sealed class DocumentOptions
{
    public const string Section = "Documents";

    /// <summary>Tamanho máximo de um PDF. Padrão: 100 MB.</summary>
    [Range(1024, 2L * 1024 * 1024 * 1024)]
    public long MaxFileSizeBytes { get; set; } = 100L * 1024 * 1024;

    /// <summary>Páginas acima deste limite são recusadas pelo worker (protege contra arquivos-bomba).</summary>
    [Range(1, 100_000)]
    public int MaxPages { get; set; } = 3000;
}
