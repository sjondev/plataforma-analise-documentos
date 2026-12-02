using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Domain.Study;
using AnaliseDocumentos.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AnaliseDocumentos.Infrastructure.Persistence.Configurations;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("Categories");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Name).HasMaxLength(Category.MaxNameLength).IsRequired();
        builder.Property(c => c.NormalizedName).HasMaxLength(Category.MaxNameLength).IsRequired();
        builder.Property(c => c.Color).HasMaxLength(20).IsUnicode(false).IsRequired();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.OwnerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => new { c.OwnerId, c.NormalizedName }).IsUnique();
    }
}

internal sealed class HighlightConfiguration : IEntityTypeConfiguration<Highlight>
{
    public void Configure(EntityTypeBuilder<Highlight> builder)
    {
        builder.ToTable("Highlights");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.RectsJson).HasMaxLength(Highlight.MaxRectsJsonLength).IsUnicode(false);
        builder.Property(h => h.Quote).HasMaxLength(Highlight.MaxQuoteLength);
        builder.Property(h => h.Note).HasMaxLength(Highlight.MaxNoteLength);
        builder.Property(h => h.Color).HasMaxLength(20).IsUnicode(false).IsRequired();
        builder.HasOne<Document>().WithMany().HasForeignKey(h => h.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(h => new { h.DocumentId, h.Page });
        builder.HasIndex(h => new { h.OwnerId, h.UpdatedAt });
    }
}

internal sealed class FlashcardConfiguration : IEntityTypeConfiguration<Flashcard>
{
    public void Configure(EntityTypeBuilder<Flashcard> builder)
    {
        builder.ToTable("Flashcards");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Front).HasMaxLength(Flashcard.MaxFrontLength).IsRequired();
        builder.Property(f => f.Back).HasMaxLength(Flashcard.MaxBackLength).IsRequired();
        builder.Property(f => f.Topic).HasMaxLength(Flashcard.MaxTopicLength);
        builder.Property(f => f.Source).HasConversion<string>().HasMaxLength(20);
        builder.HasOne<Document>().WithMany().HasForeignKey(f => f.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(f => new { f.OwnerId, f.DueAt });
        builder.HasIndex(f => new { f.DocumentId, f.CreatedAt });
    }
}

internal sealed class FlashcardReviewConfiguration : IEntityTypeConfiguration<FlashcardReview>
{
    public void Configure(EntityTypeBuilder<FlashcardReview> builder)
    {
        builder.ToTable("FlashcardReviews");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Grade).HasConversion<string>().HasMaxLength(10);
        builder.Ignore(r => r.Remembered);

        // Só o cartão apaga em cascata (documento → cartão → revisão); uma segunda cascata pelo documento seria recusada
        // pelo SQL Server (múltiplos caminhos).
        builder.HasOne<Flashcard>().WithMany().HasForeignKey(r => r.FlashcardId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => new { r.OwnerId, r.ReviewedAt });
        builder.HasIndex(r => new { r.FlashcardId, r.ReviewedAt });
    }
}

internal sealed class StudyGenerationConfiguration : IEntityTypeConfiguration<StudyGeneration>
{
    public void Configure(EntityTypeBuilder<StudyGeneration> builder)
    {
        builder.ToTable("StudyGenerations");
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).ValueGeneratedNever();
        builder.Property(g => g.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(g => g.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(g => g.Topic).HasMaxLength(StudyGeneration.MaxTopicLength);
        builder.Property(g => g.FailureReason).HasMaxLength(500);
        builder.Property(g => g.Model).HasMaxLength(100);
        builder.Property(g => g.PromptVersion).HasMaxLength(50);
        builder.HasOne<Document>().WithMany().HasForeignKey(g => g.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(g => new { g.DocumentId, g.CreatedAt });
    }
}

internal sealed class QuizConfiguration : IEntityTypeConfiguration<Quiz>
{
    public void Configure(EntityTypeBuilder<Quiz> builder)
    {
        builder.ToTable("Quizzes");
        builder.HasKey(q => q.Id);
        builder.Property(q => q.Id).ValueGeneratedNever();
        builder.Property(q => q.Title).HasMaxLength(Quiz.MaxTitleLength).IsRequired();
        builder.Property(q => q.Topic).HasMaxLength(StudyGeneration.MaxTopicLength);
        builder.Property(q => q.Model).HasMaxLength(100).IsRequired();
        builder.Property(q => q.PromptVersion).HasMaxLength(50).IsRequired();
        builder.HasOne<Document>().WithMany().HasForeignKey(q => q.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(q => q.Questions).WithOne().HasForeignKey(x => x.QuizId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(q => q.Questions).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(q => new { q.DocumentId, q.CreatedAt });
    }
}

internal sealed class QuizQuestionConfiguration : IEntityTypeConfiguration<QuizQuestion>
{
    public void Configure(EntityTypeBuilder<QuizQuestion> builder)
    {
        builder.ToTable("QuizQuestions");
        builder.HasKey(q => q.Id);
        builder.Property(q => q.Id).ValueGeneratedNever();
        builder.Property(q => q.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(q => q.Prompt).HasMaxLength(QuizQuestion.MaxPromptLength).IsRequired();
        builder.Property(q => q.OptionsJson).IsRequired();
        builder.Property(q => q.Explanation).HasMaxLength(QuizQuestion.MaxExplanationLength).IsRequired();
        builder.Ignore(q => q.Options);
        builder.HasIndex(q => new { q.QuizId, q.Ordinal });
    }
}

internal sealed class QuizAttemptConfiguration : IEntityTypeConfiguration<QuizAttempt>
{
    public void Configure(EntityTypeBuilder<QuizAttempt> builder)
    {
        builder.ToTable("QuizAttempts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.AnswersJson).HasMaxLength(1000).IsUnicode(false).IsRequired();
        builder.Ignore(a => a.Answers);
        builder.HasOne<Quiz>().WithMany().HasForeignKey(a => a.QuizId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(a => new { a.OwnerId, a.CompletedAt });
        builder.HasIndex(a => a.QuizId);
    }
}

internal sealed class ComparisonConfiguration : IEntityTypeConfiguration<Comparison>
{
    public void Configure(EntityTypeBuilder<Comparison> builder)
    {
        builder.ToTable("Comparisons");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Instruction).HasMaxLength(Comparison.MaxInstructionLength);
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.FailureReason).HasMaxLength(500);
        builder.Property(c => c.Model).HasMaxLength(100);
        builder.Property(c => c.PromptVersion).HasMaxLength(50);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.OwnerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(c => c.Documents).WithOne().HasForeignKey(d => d.ComparisonId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Documents).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(c => new { c.OwnerId, c.CreatedAt });
    }
}

internal sealed class ComparisonDocumentConfiguration : IEntityTypeConfiguration<ComparisonDocument>
{
    public void Configure(EntityTypeBuilder<ComparisonDocument> builder)
    {
        builder.ToTable("ComparisonDocuments");
        builder.HasKey(d => new { d.ComparisonId, d.DocumentId });
        // Sem cascata pelo documento (dois caminhos a partir do usuário): apagar um documento apaga as comparações dele no serviço.
        builder.HasOne<Document>().WithMany().HasForeignKey(d => d.DocumentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(d => d.DocumentId);
    }
}
