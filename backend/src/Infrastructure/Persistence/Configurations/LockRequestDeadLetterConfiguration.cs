using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class LockRequestDeadLetterConfiguration : IEntityTypeConfiguration<LockRequestDeadLetter>
{
    public void Configure(EntityTypeBuilder<LockRequestDeadLetter> builder)
    {
        builder.ToTable("LockRequestDeadLetters");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(d => d.RuleId).IsRequired().HasMaxLength(200);
        builder.Property(d => d.Severity).IsRequired().HasMaxLength(20);
        builder.Property(d => d.Reason).IsRequired();
        builder.Property(d => d.Evidence).IsRequired().HasColumnType("jsonb");
        builder.HasIndex(d => new { d.CompletedAt, d.LastAttemptAt });
    }
}
