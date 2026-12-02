using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Analysis;

/// <summary>Conversa com um ou mais documentos.</summary>
public sealed class Conversation : Entity, IOwnedResource
{
    public const int MaxDocuments = 10;
    public const int MaxTitleLength = 200;

    private readonly List<ConversationDocument> _documents = [];

    private Conversation()
    {
    }

    public Conversation(Guid ownerId, IReadOnlyCollection<Guid> documentIds, string title, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        if (documentIds.Count is 0 or > MaxDocuments)
        {
            throw new ArgumentException($"Escolha de 1 a {MaxDocuments} documentos.", nameof(documentIds));
        }

        OwnerId = ownerId;
        Title = Clip(string.IsNullOrWhiteSpace(title) ? "Nova conversa" : title.Trim());
        CreatedAt = now;
        UpdatedAt = now;
        foreach (var id in documentIds.Distinct())
        {
            _documents.Add(new ConversationDocument(Id, id));
        }
    }

    public Guid OwnerId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<ConversationDocument> Documents => _documents;

    public void Rename(string title, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Title = Clip(title.Trim());
        UpdatedAt = now;
    }

    public void Touch(DateTimeOffset now) => UpdatedAt = now;

    private static string Clip(string value) => value.Length <= MaxTitleLength ? value : value[..MaxTitleLength];
}

public sealed class ConversationDocument
{
    private ConversationDocument()
    {
    }

    internal ConversationDocument(Guid conversationId, Guid documentId)
    {
        ConversationId = conversationId;
        DocumentId = documentId;
    }

    public Guid ConversationId { get; private set; }

    public Guid DocumentId { get; private set; }
}

public enum ChatRole
{
    User,
    Assistant,
}

/// <summary>Quanto a resposta se apoia nos documentos.</summary>
public enum Grounding
{
    /// <summary>Resposta com base nos trechos citados.</summary>
    Grounded,

    /// <summary>Parte da resposta está nos documentos; o restante foi marcado como conhecimento externo.</summary>
    Partial,

    /// <summary>A informação não está nos documentos.</summary>
    NotFound,

    /// <summary>A IA recusou responder ou houve erro.</summary>
    Unanswered,
}

public sealed class ChatMessage : Entity
{
    public const int MaxQuestionLength = 4000;

    private ChatMessage()
    {
    }

    public ChatMessage(Guid conversationId, ChatRole role, string content, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        ConversationId = conversationId;
        Role = role;
        Content = content;
        CreatedAt = now;
    }

    public Guid ConversationId { get; private set; }

    public ChatRole Role { get; private set; }

    public string Content { get; private set; } = string.Empty;

    /// <summary>Referências usadas na resposta (documento, página, seção, trecho), em JSON.</summary>
    public string? CitationsJson { get; private set; }

    public Grounding? Grounding { get; private set; }

    public bool UsesExternalKnowledge { get; private set; }

    public string? Model { get; private set; }

    public string? PromptVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void SetAnswerDetails(string citationsJson, Grounding grounding, bool usesExternalKnowledge, string model, string promptVersion)
    {
        CitationsJson = citationsJson;
        Grounding = grounding;
        UsesExternalKnowledge = usesExternalKnowledge;
        Model = model;
        PromptVersion = promptVersion;
    }
}
