using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Domain.Study;
using AnaliseDocumentos.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Common.Persistence;

/// <summary>Acesso aos dados usado pelos casos de uso. Implementado pelo AppDbContext na infraestrutura.</summary>
public interface IAppDbContext
{
    DbSet<Document> Documents { get; }

    DbSet<DocumentPage> DocumentPages { get; }

    DbSet<Folder> Folders { get; }

    DbSet<Tag> Tags { get; }

    DbSet<ReadingProgress> ReadingProgress { get; }

    DbSet<Bookmark> Bookmarks { get; }

    DbSet<PageElement> PageElements { get; }

    DbSet<DocumentChunk> DocumentChunks { get; }

    DbSet<AiUsage> AiUsages { get; }

    DbSet<DocumentAnalysis> DocumentAnalyses { get; }

    DbSet<SectionSummary> SectionSummaries { get; }

    DbSet<Conversation> Conversations { get; }

    DbSet<ChatMessage> ChatMessages { get; }

    DbSet<Category> Categories { get; }

    DbSet<Highlight> Highlights { get; }

    DbSet<Flashcard> Flashcards { get; }

    DbSet<FlashcardReview> FlashcardReviews { get; }

    DbSet<TermAcceptance> TermAcceptances { get; }

    DbSet<StudyGeneration> StudyGenerations { get; }

    DbSet<Quiz> Quizzes { get; }

    DbSet<QuizAttempt> QuizAttempts { get; }

    DbSet<Comparison> Comparisons { get; }

    DbSet<DocumentAudio> DocumentAudios { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
