using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Chat;

/// <summary>Conversas com documentos: criação, histórico e resposta em streaming com referências (RAG).</summary>
public sealed partial class ChatService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ChatRetriever retriever,
    IAiGateway ai,
    AnaliseDocumentos.Application.Analysis.IAiBudget budget,
    TimeProvider clock)
{
    public const int MaxOutputTokens = 6000;
    private const int HistoryTurns = 6;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ConversationDetail> CreateAsync(CreateConversationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var ids = request.DocumentIds.Distinct().ToList();
        if (ids.Count is 0 or > Conversation.MaxDocuments)
        {
            throw Validation("documentIds", $"Escolha de 1 a {Conversation.MaxDocuments} documentos.");
        }

        var owned = await db.Documents.AsNoTracking().Where(d => d.OwnerId == ownerId && ids.Contains(d.Id)).Select(d => new { d.Id, d.Title }).ToListAsync(ct);
        if (owned.Count != ids.Count)
        {
            throw DocumentErrors.NotFound();
        }

        var title = string.IsNullOrWhiteSpace(request.Title)
            ? (owned.Count == 1 ? owned[0].Title : $"{owned.Count} documentos")
            : request.Title;
        var conversation = new Conversation(ownerId, ids, title, clock.GetUtcNow());
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync(ct);
        return await GetAsync(conversation.Id, ct);
    }

    public async Task<IReadOnlyList<ConversationSummary>> ListAsync(Guid? documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var query = db.Conversations.AsNoTracking().Where(c => c.OwnerId == ownerId);
        if (documentId is not null)
        {
            query = query.Where(c => c.Documents.Any(d => d.DocumentId == documentId));
        }

        var conversations = await query.OrderByDescending(c => c.UpdatedAt).Take(100)
            .Select(c => new { c.Id, c.Title, c.UpdatedAt, DocumentIds = c.Documents.Select(d => d.DocumentId).ToList() })
            .ToListAsync(ct);
        var docs = await DocumentInfoAsync(ownerId, conversations.SelectMany(c => c.DocumentIds).Distinct().ToList(), ct);
        return conversations
            .Select(c => new ConversationSummary(c.Id, c.Title, c.DocumentIds.Select(id => docs.GetValueOrDefault(id)).OfType<ConversationDocumentInfo>().ToList(), c.UpdatedAt))
            .ToList();
    }

    public async Task<ConversationDetail> GetAsync(Guid conversationId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var conversation = await LoadAsync(conversationId, ownerId, ct);
        var docs = await DocumentInfoAsync(ownerId, conversation.Documents.Select(d => d.DocumentId).ToList(), ct);
        var messages = await db.ChatMessages.AsNoTracking().Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.CreatedAt).ToListAsync(ct);
        return new ConversationDetail(
            conversation.Id,
            conversation.Title,
            conversation.Documents.Select(d => docs.GetValueOrDefault(d.DocumentId)).OfType<ConversationDocumentInfo>().ToList(),
            messages.Select(ToResponse).ToList(),
            conversation.UpdatedAt);
    }

    public async Task RenameAsync(Guid conversationId, RenameConversationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var conversation = await LoadAsync(conversationId, currentUser.RequiredId, ct, tracking: true);
        conversation.Rename(request.Title, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid conversationId, CancellationToken ct)
    {
        var conversation = await LoadAsync(conversationId, currentUser.RequiredId, ct, tracking: true);
        db.Conversations.Remove(conversation);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Responde uma pergunta em streaming. Validações (dono, documentos prontos, IA configurada) acontecem antes do
    /// primeiro evento, para a API ainda poder responder com o status HTTP certo.
    /// </summary>
    public async Task<IAsyncEnumerable<ChatEvent>> AskAsync(Guid conversationId, AskRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var question = request.Question.Trim();
        if (question.Length is 0 or > ChatMessage.MaxQuestionLength)
        {
            throw Validation("question", $"Escreva uma pergunta de até {ChatMessage.MaxQuestionLength} caracteres.");
        }

        var ownerId = currentUser.RequiredId;
        var conversation = await LoadAsync(conversationId, ownerId, ct, tracking: true);
        if (!ai.Status.Configured)
        {
            throw AiErrors.NotConfigured();
        }

        await budget.EnsureAvailableAsync(ownerId, ct);
        var documentIds = conversation.Documents.Select(d => d.DocumentId).ToList();
        var notReady = await db.Documents.AsNoTracking()
            .Where(d => d.OwnerId == ownerId && documentIds.Contains(d.Id) && (d.Status != DocumentStatus.Ready || d.IndexStatus != IndexStatus.Indexed))
            .Select(d => d.Title).ToListAsync(ct);
        if (notReady.Count > 0)
        {
            throw new ConflictException($"Ainda estamos preparando a busca de: {string.Join(", ", notReady)}. Tente de novo quando o processamento terminar.");
        }

        return StreamAnswerAsync(conversation, ownerId, documentIds, question, ct);
    }

    private async IAsyncEnumerable<ChatEvent> StreamAnswerAsync(
        Conversation conversation,
        Guid ownerId,
        IReadOnlyList<Guid> documentIds,
        string question,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var history = await db.ChatMessages.AsNoTracking().Where(m => m.ConversationId == conversation.Id)
            .OrderByDescending(m => m.CreatedAt).Take(HistoryTurns).ToListAsync(ct);
        history.Reverse();

        var userMessage = new ChatMessage(conversation.Id, ChatRole.User, question, clock.GetUtcNow());
        db.ChatMessages.Add(userMessage);
        if (history.Count == 0 && conversation.Title.Length > 0)
        {
            conversation.Rename(question.Length <= 80 ? question : question[..80] + "…", clock.GetUtcNow());
        }

        conversation.Touch(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);

        var retrieval = await retriever.RetrieveAsync(ownerId, documentIds, question, ct);
        var sources = retrieval.Chunks.Select((c, i) => ToCitation(i + 1, c)).ToList();
        yield return new ChatSourcesEvent(sources, retrieval.SemanticAvailable);

        var answer = new StringBuilder();
        var outcome = new AiStreamOutcome();
        string? error = null;
        string? errorCode = null;

        if (retrieval.Chunks.Count == 0)
        {
            const string NotFound = "Não encontrei nada sobre isso nos documentos desta conversa. Tente perguntar com outras palavras ou cite a página.";
            answer.Append(NotFound);
            yield return new ChatDeltaEvent(NotFound);
        }
        else
        {
            var request = new AiRequest(
                ownerId,
                "chat",
                PromptLibrary.System(PromptLibrary.Chat),
                [new AiText(BuildContext(retrieval.Chunks) + "\n\nPergunta do usuário:\n" + PromptSafety.Escape(question))],
                MaxOutputTokens,
                documentIds.Count == 1 ? documentIds[0] : null,
                history.Select(h => new AiTurn(h.Role == ChatRole.User, StripForHistory(h.Content))).ToList());

            var holdBack = new MarkerFilter();
            await using var stream = ai.StreamAsync(request, outcome, ct).GetAsyncEnumerator(ct);
            while (true)
            {
                string piece;
                try
                {
                    if (!await stream.MoveNextAsync())
                    {
                        break;
                    }

                    piece = stream.Current;
                }
                catch (AppException e)
                {
                    error = e.Message;
                    errorCode = e.Extensions.TryGetValue("code", out var code) ? code as string : null;
                    break;
                }

                answer.Append(piece);
                var visible = holdBack.Push(piece);
                if (visible.Length > 0)
                {
                    yield return new ChatDeltaEvent(visible);
                }
            }

            var rest = holdBack.Flush();
            if (rest.Length > 0)
            {
                yield return new ChatDeltaEvent(rest);
            }
        }

        var (content, grounding) = ParseAnswer(answer.ToString(), retrieval.Chunks.Count == 0);
        if (outcome.Refused)
        {
            grounding = Grounding.Unanswered;
            content = string.IsNullOrWhiteSpace(content) ? "A IA recusou responder esta pergunta." : content;
        }

        if (error is not null)
        {
            grounding = Grounding.Unanswered;
            content = string.IsNullOrWhiteSpace(content) ? error : content + "\n\n(A resposta foi interrompida: " + error + ")";
        }

        if (outcome.Truncated)
        {
            content += "\n\n(A resposta foi cortada por ter atingido o tamanho máximo.)";
        }

        var used = CitedNumbers(content).Where(n => n >= 1 && n <= sources.Count).ToHashSet();
        var citations = sources.Where(s => used.Contains(s.Number)).ToList();
        var external = content.Contains("Conhecimento externo:", StringComparison.OrdinalIgnoreCase);

        var assistant = new ChatMessage(conversation.Id, ChatRole.Assistant, content, clock.GetUtcNow());
        assistant.SetAnswerDetails(JsonSerializer.Serialize(citations, Json), grounding, external, outcome.Model, PromptLibrary.Chat.Id);
        db.ChatMessages.Add(assistant);
        conversation.Touch(clock.GetUtcNow());
        await db.SaveChangesAsync(CancellationToken.None);

        if (error is not null)
        {
            yield return new ChatErrorEvent(error, errorCode);
        }

        yield return new ChatDoneEvent(ToResponse(assistant));
    }

    /// <summary>Trechos numerados, sempre como dado (o texto do PDF não fecha as marcações).</summary>
    private static string BuildContext(IReadOnlyList<RetrievedChunk> chunks)
    {
        var sb = new StringBuilder("Trechos encontrados nos documentos do usuário:\n");
        for (var i = 0; i < chunks.Count; i++)
        {
            var c = chunks[i];
            var pages = c.PageStart == c.PageEnd ? c.PageStart.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{c.PageStart}-{c.PageEnd}";
            sb.Append("<trecho n=\"").Append(i + 1)
                .Append("\" documento=\"").Append(PromptSafety.Attribute(c.DocumentTitle))
                .Append("\" pagina=\"").Append(pages).Append('"');
            if (c.Section is not null)
            {
                sb.Append(" secao=\"").Append(PromptSafety.Attribute(c.Section)).Append('"');
            }

            sb.Append(" tipo=\"").Append(c.Kind == ChunkKind.Element ? "elemento visual interpretado" : "texto").Append("\">\n")
                .Append(PromptSafety.Escape(c.Text)).Append("\n</trecho>\n");
        }

        return sb.ToString();
    }

    internal static (string Content, Grounding Grounding) ParseAnswer(string raw, bool noSources)
    {
        var match = Marker().Match(raw);
        var grounding = noSources ? Grounding.NotFound : Grounding.Grounded;
        if (match.Success)
        {
            grounding = match.Groups[1].Value switch
            {
                "parcial" => Grounding.Partial,
                "nao-encontrado" => Grounding.NotFound,
                _ => Grounding.Grounded,
            };
        }

        var content = Marker().Replace(raw, string.Empty).Trim();
        if (grounding == Grounding.Grounded && content.Contains("Conhecimento externo:", StringComparison.OrdinalIgnoreCase))
        {
            grounding = Grounding.Partial;
        }

        return (content, grounding);
    }

    internal static IEnumerable<int> CitedNumbers(string content) =>
        Citations().Matches(content).Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));

    private static string StripForHistory(string content) => content.Length <= 2000 ? content : content[..2000] + "…";

    private static Citation ToCitation(int number, RetrievedChunk c)
    {
        var excerpt = c.Text.Length <= 320 ? c.Text : c.Text[..320] + "…";
        return new Citation(number, c.DocumentId, c.DocumentTitle, c.PageStart, c.PageEnd, c.Section, excerpt, c.Kind == ChunkKind.Element);
    }

    private static ChatMessageResponse ToResponse(ChatMessage m) => new(
        m.Id,
        m.Role,
        m.Content,
        m.CitationsJson is null ? [] : JsonSerializer.Deserialize<List<Citation>>(m.CitationsJson, Json) ?? [],
        m.Grounding,
        m.UsesExternalKnowledge,
        m.CreatedAt);

    private async Task<Conversation> LoadAsync(Guid id, Guid ownerId, CancellationToken ct, bool tracking = false)
    {
        var query = db.Conversations.Include(c => c.Documents).Where(c => c.Id == id && c.OwnerId == ownerId);
        return await (tracking ? query : query.AsNoTracking()).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Conversa não encontrada.");
    }

    private async Task<Dictionary<Guid, ConversationDocumentInfo>> DocumentInfoAsync(Guid ownerId, List<Guid> ids, CancellationToken ct) =>
        await db.Documents.AsNoTracking().Where(d => d.OwnerId == ownerId && ids.Contains(d.Id))
            .Select(d => new ConversationDocumentInfo(d.Id, d.Title, d.PageCount, d.IndexStatus.ToString()))
            .ToDictionaryAsync(d => d.Id, ct);

    private static ValidationFailedException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });

    [GeneratedRegex(@"\s*\[\[fonte:(documentos|parcial|nao-encontrado)\]\]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Marker();

    [GeneratedRegex(@"\[(\d{1,2})\]")]
    private static partial Regex Citations();

    /// <summary>Segura o fim do texto enquanto pode ser o começo da marcação [[fonte:...]], para ela não aparecer na tela.</summary>
    private sealed class MarkerFilter
    {
        private readonly StringBuilder _pending = new();

        public string Push(string piece)
        {
            _pending.Append(piece);
            var text = _pending.ToString();
            var cut = text.LastIndexOf("[[", StringComparison.Ordinal);
            if (cut < 0 && text.EndsWith('['))
            {
                cut = text.Length - 1;
            }

            if (cut < 0)
            {
                _pending.Clear();
                return text;
            }

            _pending.Clear().Append(text[cut..]);
            return text[..cut];
        }

        public string Flush()
        {
            var text = Marker().Replace(_pending.ToString(), string.Empty);
            _pending.Clear();
            return text.TrimEnd();
        }
    }
}
