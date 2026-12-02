using System.ComponentModel.DataAnnotations;
using AnaliseDocumentos.Domain.Analysis;

namespace AnaliseDocumentos.Application.Chat;

public sealed record CreateConversationRequest(
    [Required, MinLength(1), MaxLength(Conversation.MaxDocuments)] IReadOnlyList<Guid> DocumentIds,
    [MaxLength(Conversation.MaxTitleLength)] string? Title);

public sealed record AskRequest([Required, MinLength(1), MaxLength(ChatMessage.MaxQuestionLength)] string Question);

public sealed record RenameConversationRequest([Required, MaxLength(Conversation.MaxTitleLength)] string Title);

public sealed record ConversationDocumentInfo(Guid Id, string Title, int? PageCount, string IndexStatus);

public sealed record ConversationSummary(Guid Id, string Title, IReadOnlyList<ConversationDocumentInfo> Documents, DateTimeOffset UpdatedAt);

/// <summary>Referência usada numa resposta. <see cref="Number"/> é o [n] que aparece no texto.</summary>
public sealed record Citation(int Number, Guid DocumentId, string DocumentTitle, int Page, int PageEnd, string? Section, string Excerpt, bool IsVisualElement);

public sealed record ChatMessageResponse(
    Guid Id,
    ChatRole Role,
    string Content,
    IReadOnlyList<Citation> Citations,
    Grounding? Grounding,
    bool UsesExternalKnowledge,
    DateTimeOffset CreatedAt);

public sealed record ConversationDetail(
    Guid Id,
    string Title,
    IReadOnlyList<ConversationDocumentInfo> Documents,
    IReadOnlyList<ChatMessageResponse> Messages,
    DateTimeOffset UpdatedAt);

/// <summary>Eventos do streaming da resposta (Server-Sent Events).</summary>
public abstract record ChatEvent(string Type);

/// <summary>Trechos encontrados, antes da resposta começar.</summary>
public sealed record ChatSourcesEvent(IReadOnlyList<Citation> Sources, bool SemanticSearchAvailable) : ChatEvent("sources");

public sealed record ChatDeltaEvent(string Text) : ChatEvent("delta");

public sealed record ChatDoneEvent(ChatMessageResponse Message) : ChatEvent("done");

public sealed record ChatErrorEvent(string Message, string? Code) : ChatEvent("error");
