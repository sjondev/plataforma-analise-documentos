using AnaliseDocumentos.Domain.Users;
using AnaliseDocumentos.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AnaliseDocumentos.Infrastructure.Persistence.Configurations;

internal sealed class TermAcceptanceConfiguration : IEntityTypeConfiguration<TermAcceptance>
{
    public void Configure(EntityTypeBuilder<TermAcceptance> builder)
    {
        builder.ToTable("TermAcceptances");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Term).HasMaxLength(TermAcceptance.MaxTermLength).IsUnicode(false);
        builder.Property(t => t.UserAgent).HasMaxLength(512);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(t => new { t.UserId, t.Term, t.Version });
    }
}
