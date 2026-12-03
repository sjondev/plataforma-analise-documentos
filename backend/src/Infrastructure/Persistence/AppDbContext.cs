using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Auditing;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Domain.Study;
using AnaliseDocumentos.Domain.Users;
using AnaliseDocumentos.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext, IAppDbContext
{
    public DbSet<UserSession> UserSessions => Set<UserSession>();

    public DbSet<TermAcceptance> TermAcceptances => Set<TermAcceptance>();

    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentPage> DocumentPages => Set<DocumentPage>();

    public DbSet<Folder> Folders => Set<Folder>();

    public DbSet<Tag> Tags => Set<Tag>();

    public DbSet<ReadingProgress> ReadingProgress => Set<ReadingProgress>();

    public DbSet<Bookmark> Bookmarks => Set<Bookmark>();

    public DbSet<PageElement> PageElements => Set<PageElement>();

    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();

    public DbSet<AiUsage> AiUsages => Set<AiUsage>();

    public DbSet<DocumentAnalysis> DocumentAnalyses => Set<DocumentAnalysis>();

    public DbSet<SectionSummary> SectionSummaries => Set<SectionSummary>();

    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Highlight> Highlights => Set<Highlight>();

    public DbSet<Flashcard> Flashcards => Set<Flashcard>();

    public DbSet<FlashcardReview> FlashcardReviews => Set<FlashcardReview>();

    public DbSet<StudyGeneration> StudyGenerations => Set<StudyGeneration>();

    public DbSet<Quiz> Quizzes => Set<Quiz>();

    public DbSet<QuizAttempt> QuizAttempts => Set<QuizAttempt>();

    public DbSet<Comparison> Comparisons => Set<Comparison>();

    public DbSet<DocumentAudio> DocumentAudios => Set<DocumentAudio>();

    /// <summary>Chaves que protegem cookies e tokens. Ficam no banco para sobreviver a reinícios e funcionar com várias instâncias.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);
        builder.HasDefaultSchema("app");
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Outbox/inbox do MassTransit: mensagens saem na mesma transação dos dados e chegam uma vez só.
        builder.AddInboxStateEntity();
        builder.AddOutboxMessageEntity();
        builder.AddOutboxStateEntity();
    }
}
