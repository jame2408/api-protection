using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class SecurityEventAlertConfiguration : IEntityTypeConfiguration<SecurityEventAlert>
{
    public void Configure(EntityTypeBuilder<SecurityEventAlert> builder)
    {
        builder.ToTable("SecurityEventAlerts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Type).HasMaxLength(40);
        builder.Property(a => a.Target).HasMaxLength(200);
        builder.Property(a => a.TenantId).HasMaxLength(200);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.AcknowledgedBy).HasMaxLength(200);
        builder.Property(a => a.ResolvedBy).HasMaxLength(200);
        builder.Property(a => a.Resolution).HasMaxLength(1000);
        // 同一目標最多一筆未結案；背景評估也靠它逐頁走過未結案的告警。
        builder.HasIndex(a => new { a.Type, a.Target }).IsUnique().HasFilter("\"Status\" <> 'Resolved'");
        builder.HasIndex(a => new { a.Type, a.Target, a.ResolvedAt });
        builder.HasIndex(a => new { a.Type, a.LastNotifiedAt });
        builder.HasIndex(a => new { a.RaisedAt, a.Id });
        builder.HasIndex(a => a.ResolvedAt);
        builder.Ignore(a => a.DomainEvents);
        builder.Property<uint>("Version").IsRowVersion();
    }
}
