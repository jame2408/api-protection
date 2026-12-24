using System.Text.Json;
using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class SecurityAlertSettingsConfiguration : IEntityTypeConfiguration<SecurityAlertSettings>
{
    public void Configure(EntityTypeBuilder<SecurityAlertSettings> builder)
    {
        builder.ToTable("SecurityAlertSettings");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasMaxLength(20);
        // 規則只會整組換掉，參考比較就看得出變更。
        builder.Property(s => s.Rules)
            .HasColumnType("jsonb")
            .IsRequired()
            .HasConversion(
                rules => JsonSerializer.Serialize(rules, JsonSerializerOptions.Web),
                json => JsonSerializer.Deserialize<List<SecurityAlertRule>>(json, JsonSerializerOptions.Web)!);
        builder.Property(s => s.UpdatedBy).HasMaxLength(200);
        builder.Property(s => s.Version).IsRowVersion();
        builder.Ignore(s => s.DomainEvents);
    }
}
