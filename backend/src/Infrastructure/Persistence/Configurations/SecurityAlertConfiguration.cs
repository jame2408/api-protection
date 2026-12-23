using System.Text.Json;
using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class SecurityAlertConfiguration : IEntityTypeConfiguration<SecurityAlert>
{
    public void Configure(EntityTypeBuilder<SecurityAlert> builder)
    {
        builder.ToTable("SecurityAlerts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(a => a.Severity).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Status).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Details)
            .HasColumnType("jsonb")
            .IsRequired()
            .HasConversion(
                details => JsonSerializer.Serialize(details, JsonSerializerOptions.Web),
                json => JsonSerializer.Deserialize<AlertDetails>(json, JsonSerializerOptions.Web)!);
        // cooldown 查詢：同規則＋同金鑰最近一筆。
        builder.HasIndex(a => new { a.RuleId, a.KeyId, a.DetectedAt });
        builder.HasIndex(a => new { a.TenantId, a.DetectedAt });
        builder.Ignore(a => a.DomainEvents);
        // ADR-033 §3: xmin 為樂觀並行權杖。
        builder.Property<uint>("Version").IsRowVersion();
    }
}
