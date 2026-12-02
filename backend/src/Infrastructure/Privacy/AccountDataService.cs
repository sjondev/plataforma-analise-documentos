using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Auditing;
using AnaliseDocumentos.Application.Common.Messaging;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Infrastructure.Identity;
using AnaliseDocumentos.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Infrastructure.Privacy;

/// <summary>
/// Direitos do titular (LGPD, art. 18): acesso/portabilidade (exportar tudo) e eliminação (excluir a conta e os dados).
/// </summary>
public sealed class AccountDataService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    IObjectStorage storage,
    IMessagePublisher publisher,
    IAuditLog audit,
    TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
    };

    /// <summary>
    /// Gera um ZIP com todos os dados da pessoa (JSON legível) e os PDFs originais. Escreve num arquivo temporário,
    /// apagado ao fechar o stream devolvido.
    /// </summary>
    public async Task<Stream> ExportAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString()) ?? throw new InvalidOperationException("Usuário não encontrado.");
        var temp = new FileStream(Path.Combine(Path.GetTempPath(), $"export-{Guid.NewGuid():N}.zip"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            using (var zip = new ZipArchive(temp, ZipArchiveMode.Create, leaveOpen: true))
            {
                await WriteTextAsync(zip, "LEIA-ME.txt", ReadMe(clock.GetUtcNow()));
                await WriteJsonAsync(zip, "conta.json", new
                {
                    user.Id,
                    Nome = user.DisplayName,
                    user.Email,
                    EmailConfirmado = user.EmailConfirmed,
                    CriadaEm = user.CreatedAt,
                }, ct);

                var documents = await db.Documents.AsNoTracking().Include(d => d.Tags).Where(d => d.OwnerId == userId).OrderBy(d => d.CreatedAt).ToListAsync(ct);
                await WriteJsonAsync(zip, "documentos.json", documents, ct);
                foreach (var document in documents)
                {
                    var folder = $"documentos/{document.Id:N}";
                    var pages = await db.DocumentPages.AsNoTracking().Where(p => p.DocumentId == document.Id).OrderBy(p => p.Number).ToListAsync(ct);
                    await WriteJsonAsync(zip, $"{folder}/paginas.json", pages, ct);
                    var elements = await db.PageElements.AsNoTracking().Where(e => e.DocumentId == document.Id).OrderBy(e => e.PageNumber).ThenBy(e => e.Ordinal).ToListAsync(ct);
                    await WriteJsonAsync(zip, $"{folder}/elementos-visuais.json", elements, ct);
                    await using var stored = await storage.OpenReadAsync(document.StorageKey, null, ct);
                    if (stored is not null)
                    {
                        var entry = zip.CreateEntry($"{folder}/{SafeName(document.OriginalFileName)}", CompressionLevel.NoCompression);
                        await using var target = entry.Open();
                        await stored.Content.CopyToAsync(target, ct);
                    }
                }

                await WriteJsonAsync(zip, "pastas.json", await db.Folders.AsNoTracking().Where(f => f.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "etiquetas.json", await db.Tags.AsNoTracking().Where(t => t.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "categorias.json", await db.Categories.AsNoTracking().Where(c => c.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "progresso-de-leitura.json", await db.ReadingProgress.AsNoTracking().Where(r => r.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "marcadores.json", await db.Bookmarks.AsNoTracking().Where(b => b.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "destaques-e-anotacoes.json", await db.Highlights.AsNoTracking().Where(h => h.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "analises.json", await db.DocumentAnalyses.AsNoTracking().Where(a => a.OwnerId == userId).OrderBy(a => a.CreatedAt).ToListAsync(ct), ct);
                var conversations = await db.Conversations.AsNoTracking().Include(c => c.Documents).Where(c => c.OwnerId == userId).ToListAsync(ct);
                var conversationIds = conversations.Select(c => c.Id).ToList();
                var messages = await db.ChatMessages.AsNoTracking().Where(m => conversationIds.Contains(m.ConversationId)).OrderBy(m => m.CreatedAt).ToListAsync(ct);
                await WriteJsonAsync(zip, "conversas.json", conversations.Select(c => new { Conversa = c, Mensagens = messages.Where(m => m.ConversationId == c.Id) }), ct);
                await WriteJsonAsync(zip, "flashcards.json", await db.Flashcards.AsNoTracking().Where(f => f.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "flashcard-reviews.json", await db.FlashcardReviews.AsNoTracking().Where(r => r.OwnerId == userId).OrderBy(r => r.ReviewedAt).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "questionarios.json", await db.Quizzes.AsNoTracking().Include(q => q.Questions).Where(q => q.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "tentativas-de-questionario.json", await db.QuizAttempts.AsNoTracking().Where(a => a.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "geracoes-de-estudo.json", await db.StudyGenerations.AsNoTracking().Where(g => g.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "comparacoes.json", await db.Comparisons.AsNoTracking().Include(c => c.Documents).Where(c => c.OwnerId == userId).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "uso-de-ia.json", await db.AiUsages.AsNoTracking().Where(u => u.UserId == userId).OrderBy(u => u.CreatedAt).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "termos-aceitos.json", await db.TermAcceptances.AsNoTracking().Where(t => t.UserId == userId).OrderBy(t => t.AcceptedAt).Select(t => new { t.Term, t.Version, t.AcceptedAt, t.UserAgent }).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "sessoes.json", await db.UserSessions.AsNoTracking().Where(s => s.UserId == userId).Select(s => new { s.Id, s.CreatedAt, s.LastSeenAt, s.ExpiresAt, s.RevokedAt, s.UserAgent }).ToListAsync(ct), ct);
                await WriteJsonAsync(zip, "registro-de-atividades.json", await db.AuditEvents.AsNoTracking().Where(a => a.UserId == userId).OrderBy(a => a.OccurredAt).ToListAsync(ct), ct);
            }

            await audit.RecordAsync(AuditEventTypes.DataExported, userId, cancellationToken: ct);
            temp.Position = 0;
            return temp;
        }
        catch
        {
            await temp.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Exclui a conta e todos os dados: documentos (arquivo, imagens das páginas e índice de busca, apagados pelos
    /// workers), análises, conversas, estudo, sessões. Fica só o registro de atividades, pelo prazo de retenção legal.
    /// </summary>
    public async Task<bool> DeleteAccountAsync(Guid userId, string password, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !await users.CheckPasswordAsync(user, password))
        {
            return false;
        }

        var documents = await db.Documents.AsNoTracking().Where(d => d.OwnerId == userId).Select(d => new { d.Id, d.StorageKey }).ToListAsync(ct);
        // Com repetição automática de falhas transitórias ligada, a transação precisa rodar dentro da estratégia do EF.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Relações sem cascata (ver configurações) primeiro; o resto cai em cascata com o usuário.
            await db.Comparisons.Where(c => c.OwnerId == userId).ExecuteDeleteAsync(ct);
            await db.Conversations.Where(c => c.OwnerId == userId).ExecuteDeleteAsync(ct);
            await db.Documents.Where(d => d.OwnerId == userId).ExecuteDeleteAsync(ct);

            // Arquivos e índice de busca: apagados pelos workers, com a mensagem gravada na mesma transação (outbox).
            foreach (var document in documents)
            {
                await publisher.PublishAsync(new DeleteStoredFile(document.StorageKey), ct);
                await publisher.PublishAsync(new DeleteDocumentIndex(document.Id, userId), ct);
            }

            await db.SaveChangesAsync(ct);
            var result = await users.DeleteAsync(user);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException("Não foi possível excluir a conta: " + string.Join("; ", result.Errors.Select(e => e.Code)));
            }

            await tx.CommitAsync(ct);
        });

        await audit.RecordAsync(AuditEventTypes.AccountDeleted, userId, details: new Dictionary<string, string?> { ["documents"] = documents.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }, cancellationToken: CancellationToken.None);
        return true;
    }

    private static async Task WriteJsonAsync<T>(ZipArchive zip, string name, T value, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await JsonSerializer.SerializeAsync(stream, value, Json, ct);
    }

    private static async Task WriteTextAsync(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
    }

    private static string SafeName(string name)
    {
        var clean = string.Concat(Path.GetFileName(name).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return string.IsNullOrWhiteSpace(clean) ? "documento.pdf" : clean;
    }

    private static string ReadMe(DateTimeOffset now) => $"""
        Seus dados na Plataforma de Análise de Documentos
        Gerado em {now:yyyy-MM-dd HH:mm} (UTC).

        conta.json                       nome, e-mail e data de criação
        documentos.json                  seus documentos (título, pasta, categoria, etiquetas, situação)
        documentos/<id>/                 PDF original, texto de cada página e elementos visuais interpretados
        analises.json, conversas.json    análises e conversas com a IA, com as referências
        flashcards.json, questionarios.json, tentativas-de-questionario.json, comparacoes.json
        destaques-e-anotacoes.json, marcadores.json, progresso-de-leitura.json
        pastas.json, etiquetas.json, categorias.json
        uso-de-ia.json                   cada chamada de IA (tokens e custo estimado)
        sessoes.json                     logins (data e navegador)
        registro-de-atividades.json      eventos de segurança da conta (login, troca de senha etc.)

        Os arquivos .json podem ser abertos em qualquer editor de texto.
        """;
}
