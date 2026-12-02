using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AnaliseDocumentos.Infrastructure.Persistence.Configurations;

internal sealed class PageElementConfiguration : IEntityTypeConfiguration<PageElement>
{
    public void Configure(EntityTypeBuilder<PageElement> builder)
    {
        builder.ToTable("PageElements");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Title).HasMaxLength(300);
        builder.Property(e => e.Model).HasMaxLength(100).IsRequired();
        builder.Property(e => e.PromptVersion).HasMaxLength(50).IsRequired();
        builder.HasOne<Document>().WithMany().HasForeignKey(e => e.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(e => new { e.DocumentId, e.PageNumber, e.Ordinal });
    }
}

internal sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("DocumentChunks");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.Section).HasMaxLength(DocumentChunk.MaxSectionLength);
        builder.HasOne<Document>().WithMany().HasForeignKey(c => c.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => new { c.DocumentId, c.Ordinal });
        builder.HasIndex(c => new { c.OwnerId, c.DocumentId });
    }
}

internal sealed class AiUsageConfiguration : IEntityTypeConfiguration<AiUsage>
{
    public void Configure(EntityTypeBuilder<AiUsage> builder)
    {
        builder.ToTable("AiUsage");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.Property(u => u.Operation).HasMaxLength(40).IsRequired();
        builder.Property(u => u.Provider).HasMaxLength(40).IsRequired();
        builder.Property(u => u.Model).HasMaxLength(100).IsRequired();
        builder.Property(u => u.CostUsd).HasPrecision(18, 6);
        // Sem FK para documento: o registro de custo continua valendo depois que o documento é apagado.
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(u => u.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(u => new { u.UserId, u.CreatedAt });
    }
}

internal sealed class DocumentAnalysisConfiguration : IEntityTypeConfiguration<DocumentAnalysis>
{
    public void Configure(EntityTypeBuilder<DocumentAnalysis> builder)
    {
        builder.ToTable("DocumentAnalyses");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Mode).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Instruction).HasMaxLength(DocumentAnalysis.MaxInstructionLength);
        builder.Property(a => a.FailureReason).HasMaxLength(500);
        builder.Property(a => a.Model).HasMaxLength(100);
        builder.Property(a => a.PromptVersion).HasMaxLength(50);
        builder.HasOne<Document>().WithMany().HasForeignKey(a => a.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(a => new { a.DocumentId, a.CreatedAt });
    }
}

internal sealed class SectionSummaryConfiguration : IEntityTypeConfiguration<SectionSummary>
{
    public void Configure(EntityTypeBuilder<SectionSummary> builder)
    {
        builder.ToTable("SectionSummaries");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Title).HasMaxLength(300);
        builder.Property(s => s.Model).HasMaxLength(100).IsRequired();
        builder.Property(s => s.PromptVersion).HasMaxLength(50).IsRequired();
        builder.HasOne<Document>().WithMany().HasForeignKey(s => s.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.DocumentId, s.PromptVersion, s.Model, s.Level, s.Ordinal });
    }
}

internal sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("Conversations");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Title).HasMaxLength(Conversation.MaxTitleLength).IsRequired();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.OwnerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(c => c.Documents).WithOne().HasForeignKey(d => d.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Documents).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(c => new { c.OwnerId, c.UpdatedAt });
    }
}

internal sealed class ConversationDocumentConfiguration : IEntityTypeConfiguration<ConversationDocument>
{
    public void Configure(EntityTypeBuilder<ConversationDocument> builder)
    {
        builder.ToTable("ConversationDocuments");
        builder.HasKey(d => new { d.ConversationId, d.DocumentId });
        // Apagar o documento tira ele das conversas (SQL Server não aceita dois caminhos de cascata a partir do usuário).
        builder.HasOne<Document>().WithMany().HasForeignKey(d => d.DocumentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(d => d.DocumentId);
    }
}

internal sealed class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("ChatMessages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Grounding).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Model).HasMaxLength(100);
        builder.Property(m => m.PromptVersion).HasMaxLength(50);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => new { m.ConversationId, m.CreatedAt });
    }
}
