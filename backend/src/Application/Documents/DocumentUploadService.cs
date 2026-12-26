using AnaliseDocumentos.Application.Common.Observability;
using System.Security.Cryptography;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Messaging;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Application.Documents;

/// <summary>
/// Recebe um PDF: valida tamanho, passa no antivírus, confere a assinatura %PDF, calcula o SHA-256, detecta duplicado,
/// guarda no armazenamento e enfileira o processamento (na mesma transação, pela outbox).
/// </summary>
public sealed partial class DocumentUploadService(
    IAppDbContext db,
    IObjectStorage storage,
    IMalwareScanner scanner,
    IMessagePublisher publisher,
    ICurrentUser currentUser,
    IOptions<DocumentOptions> options,
    TimeProvider clock,
    ILogger<DocumentUploadService> logger)
{
    private const int SignatureWindow = 1024;
    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();

    /// <summary>Processa um upload. <paramref name="content"/> é o arquivo já salvo em disco temporário (precisa permitir Seek).</summary>
    public async Task<DocumentResponse> UploadAsync(
        Stream content, string fileName, Guid? folderId, bool allowDuplicate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanSeek)
        {
            throw new ArgumentException("O conteúdo precisa permitir Seek.", nameof(content));
        }

        var ownerId = currentUser.RequiredId;
        var length = content.Length;
        if (length == 0)
        {
            throw new RejectedFileException("O arquivo está vazio.");
        }

        if (length > options.Value.MaxFileSizeBytes)
        {
            throw new RejectedFileException($"O arquivo passa do limite de {options.Value.MaxFileSizeBytes / (1024 * 1024)} MB.");
        }

        // Antivírus primeiro: todo arquivo recebido é verificado, seja qual for o formato.
        content.Position = 0;
        var scan = await scanner.ScanAsync(content, ct);
        switch (scan.Verdict)
        {
            case MalwareScanVerdict.Infected:
                LogInfected(logger, ownerId, scan.ThreatName ?? "desconhecida");
                throw new RejectedFileException("O arquivo foi bloqueado pela verificação de segurança.");
            case MalwareScanVerdict.Unavailable:
                throw new ServiceUnavailableException("A verificação de segurança está indisponível. Tente de novo em alguns minutos.");
        }

        if (!await HasPdfSignatureAsync(content, ct))
        {
            throw new RejectedFileException("Este arquivo não é um PDF válido.");
        }

        var sha256 = await HashAsync(content, ct);

        if (!allowDuplicate)
        {
            var existing = await db.Documents.AsNoTracking()
                .Where(d => d.OwnerId == ownerId && d.Sha256 == sha256)
                .Select(d => new { d.Id, d.Title })
                .FirstOrDefaultAsync(ct);
            if (existing is not null)
            {
                var conflict = new ConflictException($"Você já enviou este arquivo como \"{existing.Title}\".");
                conflict.Extensions["code"] = "duplicate";
                conflict.Extensions["existingDocumentId"] = existing.Id;
                throw conflict;
            }
        }

        if (folderId is not null && !await db.Folders.AnyAsync(f => f.Id == folderId && f.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.FolderNotFound();
        }

        var now = clock.GetUtcNow();
        var document = new Document(ownerId, Path.GetFileName(fileName), length, sha256, now);
        document.MoveTo(folderId, now);
        document.Enqueue(now);

        content.Position = 0;
        await storage.PutAsync(document.StorageKey, content, "application/pdf", ct);

        try
        {
            db.Documents.Add(document);
            await publisher.PublishAsync(new ProcessDocument(document.Id, ownerId), ct);
            await db.SaveChangesAsync(ct);
            Telemetry.DocumentsUploaded.Add(1);
        }
        catch
        {
            // Sem registro no banco o arquivo ficaria órfão.
            await storage.DeleteAsync(document.StorageKey, CancellationToken.None);
            throw;
        }

        LogUploaded(logger, document.Id, ownerId, length);
        return await db.LoadResponseAsync(ownerId, document.Id, ct);
    }

    internal static async Task<bool> HasPdfSignatureAsync(Stream content, CancellationToken ct)
    {
        content.Position = 0;
        var buffer = new byte[SignatureWindow];
        var read = 0;
        int n;
        while (read < buffer.Length && (n = await content.ReadAsync(buffer.AsMemory(read), ct)) > 0)
        {
            read += n;
        }

        // A especificação permite lixo antes do cabeçalho; leitores aceitam até 1024 bytes.
        return buffer.AsSpan(0, read).IndexOf(PdfSignature) >= 0;
    }

    private static async Task<string> HashAsync(Stream content, CancellationToken ct)
    {
        content.Position = 0;
        var hash = await SHA256.HashDataAsync(content, ct);
        return Convert.ToHexString(hash);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Documento {DocumentId} enviado por {OwnerId} ({Bytes} bytes)")]
    private static partial void LogUploaded(ILogger logger, Guid documentId, Guid ownerId, long bytes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Upload bloqueado pelo antivírus. Usuário {OwnerId}, ameaça {Threat}")]
    private static partial void LogInfected(ILogger logger, Guid ownerId, string threat);
}
