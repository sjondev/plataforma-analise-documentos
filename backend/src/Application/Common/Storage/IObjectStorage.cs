namespace AnaliseDocumentos.Application.Common.Storage;

/// <summary>Armazenamento dos arquivos (compatível com S3). Os arquivos nunca ficam acessíveis direto pela internet.</summary>
public interface IObjectStorage
{
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    /// <summary>Abre o arquivo inteiro ou um intervalo de bytes (inclusive). Null se o arquivo não existe.</summary>
    Task<StoredObject?> OpenReadAsync(string key, ByteRange? range, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);

    /// <summary>Apaga todos os arquivos cujo nome começa com o prefixo (ex.: imagens das páginas de um documento).</summary>
    Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken);
}

public readonly record struct ByteRange(long From, long To);

/// <summary>Conteúdo lido. <see cref="TotalLength"/> é o tamanho do arquivo inteiro, mesmo quando foi pedido um intervalo.</summary>
public sealed class StoredObject(Stream content, long length, long totalLength, ByteRange? range) : IAsyncDisposable, IDisposable
{
    public Stream Content { get; } = content;

    public long Length { get; } = length;

    public long TotalLength { get; } = totalLength;

    public ByteRange? Range { get; } = range;

    public ValueTask DisposeAsync() => Content.DisposeAsync();

    public void Dispose() => Content.Dispose();
}

/// <summary>Antivírus usado antes de aceitar qualquer arquivo.</summary>
public interface IMalwareScanner
{
    Task<MalwareScanResult> ScanAsync(Stream content, CancellationToken cancellationToken);
}

public enum MalwareScanVerdict
{
    Clean,
    Infected,

    /// <summary>O antivírus não respondeu. Por segurança o upload é recusado (falha fechada).</summary>
    Unavailable,
}

public sealed record MalwareScanResult(MalwareScanVerdict Verdict, string? ThreatName = null);
