using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class SecurityEventRecordConfiguration : IEntityTypeConfiguration<SecurityEventRecord>
{
    public void Configure(EntityTypeBuilder<SecurityEventRecord> builder)
    {
        builder.ToTable("SecurityEvents");
        builder.HasKey(e => e.EventId);
        builder.Property(e => e.EventId).ValueGeneratedNever();
        builder.Property(e => e.Type).HasMaxLength(40);
        builder.Property(e => e.Reason).HasMaxLength(100);
        builder.Property(e => e.SourceIp).HasMaxLength(64);
        builder.Property(e => e.Subject).HasMaxLength(200);
        builder.Property(e => e.Role).HasMaxLength(50);
        builder.Property(e => e.TenantId).HasMaxLength(200);
        builder.Property(e => e.TargetTenantId).HasMaxLength(200);
        builder.Property(e => e.Method).HasMaxLength(10);
        builder.Property(e => e.Route).HasMaxLength(200);
        builder.Property(e => e.UserAgent).HasMaxLength(256);
        builder.Property(e => e.Agent).HasMaxLength(200);
        builder.HasIndex(e => new { e.FirstSeenAt, e.EventId });
        builder.HasIndex(e => new { e.Subject, e.FirstSeenAt });
        builder.HasIndex(e => new { e.SourceIp, e.FirstSeenAt });
        builder.HasIndex(e => new { e.Type, e.FirstSeenAt });
        builder.HasIndex(e => new { e.TenantId, e.FirstSeenAt });
        builder.HasIndex(e => new { e.TargetTenantId, e.FirstSeenAt });
    }
}
