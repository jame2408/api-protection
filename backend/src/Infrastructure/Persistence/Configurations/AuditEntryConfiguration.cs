using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.HasKey(e => e.EventId);
        builder.Property(e => e.EventId).ValueGeneratedNever();
        builder.Property(e => e.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(e => e.ActorType).IsRequired().HasMaxLength(20);
        builder.Property(e => e.ActorId).IsRequired().HasMaxLength(200);
        builder.Property(e => e.ActorName).IsRequired();
        builder.Property(e => e.ActorAgent).HasMaxLength(200);
        builder.Property(e => e.Action).IsRequired().HasMaxLength(100);
        builder.Property(e => e.ResourceType).IsRequired().HasMaxLength(200);
        builder.Property(e => e.ResourceId).IsRequired().HasMaxLength(200);
        builder.Property(e => e.SnapshotBefore).HasColumnType("jsonb");
        builder.Property(e => e.SnapshotAfter).HasColumnType("jsonb");
        builder.HasIndex(e => new { e.TenantId, e.OccurredAt, e.EventId })
            .IsDescending(false, true, false);
        // 到期清除不分租戶。
        builder.HasIndex(e => e.OccurredAt);
    }
}
