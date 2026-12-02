using System.Globalization;
using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Infrastructure.Configuration;
using Microsoft.Extensions.Options;
using ByteRange = AnaliseDocumentos.Application.Common.Storage.ByteRange;
using S3ByteRange = Amazon.S3.Model.ByteRange;

namespace AnaliseDocumentos.Infrastructure.Storage;

/// <summary>Armazenamento compatível com S3 (SeaweedFS no desenvolvimento). Os objetos são sempre privados.</summary>
internal sealed class S3ObjectStorage(IAmazonS3 s3, IOptions<StorageOptions> options) : IObjectStorage
{
    private string Bucket => options.Value.Bucket;

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        var request = new PutObjectRequest
        {
            BucketName = Bucket,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            AutoCloseStream = false,
            UseChunkEncoding = false,
        };
        await s3.PutObjectAsync(request, cancellationToken);
    }

    public async Task<StoredObject?> OpenReadAsync(string key, ByteRange? range, CancellationToken cancellationToken)
    {
        var request = new GetObjectRequest { BucketName = Bucket, Key = key };
        if (range is { } r)
        {
            request.ByteRange = new S3ByteRange(r.From, r.To);
        }

        try
        {
            var response = await s3.GetObjectAsync(request, cancellationToken);
            var length = response.ContentLength;
            var total = range is null ? length : ParseTotal(response.ContentRange) ?? length;
            var actual = range is { } rr ? new ByteRange(rr.From, rr.From + length - 1) : (ByteRange?)null;
            return new StoredObject(response.ResponseStream, length, total, actual);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        await s3.DeleteObjectAsync(Bucket, key, cancellationToken);

    public async Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = Bucket, Prefix = prefix, ContinuationToken = token }, cancellationToken);
            // Apaga um a um: nem todo S3 compatível aceita DeleteObjects (que exige Content-MD5).
            foreach (var item in page.S3Objects ?? [])
            {
                await s3.DeleteObjectAsync(Bucket, item.Key, cancellationToken);
            }

            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
    }

    /// <summary>"bytes 0-99/1234" → 1234.</summary>
    private static long? ParseTotal(string? contentRange)
    {
        var slash = contentRange?.LastIndexOf('/') ?? -1;
        return slash >= 0 && long.TryParse(contentRange![(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var total) ? total : null;
    }
}

/// <summary>Cria o bucket na primeira subida (idempotente).</summary>
public sealed class StorageBucketInitializer(IAmazonS3 s3, IOptions<StorageOptions> options)
{
    public async Task EnsureBucketAsync(CancellationToken cancellationToken)
    {
        try
        {
            await s3.PutBucketAsync(new PutBucketRequest { BucketName = options.Value.Bucket }, cancellationToken);
        }
        catch (AmazonS3Exception e) when (e.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
        {
        }
    }
}
