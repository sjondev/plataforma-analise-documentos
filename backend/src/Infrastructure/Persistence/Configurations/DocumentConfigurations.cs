using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AnaliseDocumentos.Infrastructure.Persistence.Configurations;

internal sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.ToTable("Documents");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Title).HasMaxLength(Document.MaxTitleLength).IsRequired();
        builder.Property(d => d.OriginalFileName).HasMaxLength(255).IsRequired();
        builder.Property(d => d.Sha256).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        builder.Property(d => d.StorageKey).HasMaxLength(300).IsUnicode(false).IsRequired();
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.Stage).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.FailureReason).HasMaxLength(500);
        builder.Property(d => d.IndexStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.IndexFailureReason).HasMaxLength(500);
        builder.Property(d => d.VisualStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.VisualStatusReason).HasMaxLength(500);
        // Sem rowversion de propósito: o usuário (título, pasta, favorito) e o worker (situação, progresso)
        // alteram colunas diferentes, e o EF grava só as colunas alteradas.
        builder.Ignore(d => d.ProgressPercent);

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.OwnerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Folder>().WithMany().HasForeignKey(d => d.FolderId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Category>().WithMany().HasForeignKey(d => d.CategoryId).OnDelete(DeleteBehavior.NoAction);

        builder.HasMany(d => d.Pages).WithOne().HasForeignKey(p => p.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(d => d.Pages).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(d => d.Tags).WithOne().HasForeignKey(t => t.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(d => d.Tags).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(d => new { d.OwnerId, d.Sha256 });
        builder.HasIndex(d => new { d.OwnerId, d.UpdatedAt });
        builder.HasIndex(d => new { d.OwnerId, d.LastOpenedAt });
        builder.HasIndex(d => new { d.OwnerId, d.FolderId });
        builder.HasIndex(d => new { d.OwnerId, d.CategoryId });
    }
}

internal sealed class DocumentPageConfiguration : IEntityTypeConfiguration<DocumentPage>
{
    public void Configure(EntityTypeBuilder<DocumentPage> builder)
    {
        builder.ToTable("DocumentPages");
        builder.HasKey(p => new { p.DocumentId, p.Number });
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Limitation).HasMaxLength(DocumentPage.MaxLimitationLength);
        builder.Property(p => p.TextSource).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.VisualStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.VisualLimitation).HasMaxLength(DocumentPage.MaxLimitationLength);
    }
}

internal sealed class FolderConfiguration : IEntityTypeConfiguration<Folder>
{
    public void Configure(EntityTypeBuilder<Folder> builder)
    {
        builder.ToTable("Folders");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Name).HasMaxLength(Folder.MaxNameLength).IsRequired();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(f => f.OwnerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Folder>().WithMany().HasForeignKey(f => f.ParentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(f => new { f.OwnerId, f.ParentId, f.Name }).IsUnique();
    }
}

internal sealed class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> builder)
    {
        builder.ToTable("Tags");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Name).HasMaxLength(Tag.MaxNameLength).IsRequired();
        builder.Property(t => t.NormalizedName).HasMaxLength(Tag.MaxNameLength).IsRequired();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.OwnerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(t => new { t.OwnerId, t.NormalizedName }).IsUnique();
    }
}

internal sealed class DocumentTagConfiguration : IEntityTypeConfiguration<DocumentTag>
{
    public void Configure(EntityTypeBuilder<DocumentTag> builder)
    {
        builder.ToTable("DocumentTags");
        builder.HasKey(t => new { t.DocumentId, t.TagId });

        // Sem cascata pelo lado da tag: o SQL Server não aceita dois caminhos de cascata a partir do usuário.
        builder.HasOne<Tag>().WithMany().HasForeignKey(t => t.TagId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(t => t.TagId);
    }
}

internal sealed class ReadingProgressConfiguration : IEntityTypeConfiguration<ReadingProgress>
{
    public void Configure(EntityTypeBuilder<ReadingProgress> builder)
    {
        builder.ToTable("ReadingProgress");
        builder.HasKey(r => r.DocumentId);
        builder.HasOne<Document>().WithMany().HasForeignKey(r => r.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => r.OwnerId);
    }
}

internal sealed class BookmarkConfiguration : IEntityTypeConfiguration<Bookmark>
{
    public void Configure(EntityTypeBuilder<Bookmark> builder)
    {
        builder.ToTable("Bookmarks");
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.Property(b => b.Label).HasMaxLength(Bookmark.MaxLabelLength);
        builder.HasOne<Document>().WithMany().HasForeignKey(b => b.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(b => new { b.DocumentId, b.Page });
    }
}

internal sealed class DocumentAudioConfiguration : IEntityTypeConfiguration<DocumentAudio>
{
    public void Configure(EntityTypeBuilder<DocumentAudio> builder)
    {
        builder.ToTable("DocumentAudios");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Title).HasMaxLength(DocumentAudio.MaxTitleLength);
        builder.Property(a => a.Provider).HasMaxLength(40).IsUnicode(false).IsRequired();
        builder.Property(a => a.Voice).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.StorageKey).HasMaxLength(300).IsUnicode(false);
        builder.Property(a => a.FailureReason).HasMaxLength(500);
        builder.HasOne<Document>().WithMany().HasForeignKey(a => a.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(a => new { a.DocumentId, a.CreatedAt });
        builder.HasIndex(a => new { a.OwnerId, a.Status });
    }
}
