using System.Text.Json;
using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class UsageBaselineConfiguration : IEntityTypeConfiguration<UsageBaseline>
{
    public void Configure(EntityTypeBuilder<UsageBaseline> builder)
    {
        builder.ToTable("UsageBaselines");
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).HasColumnName("KeyId").ValueGeneratedNever();
        builder.Property(b => b.PausedPeriods)
            .HasColumnType("jsonb")
            .IsRequired()
            .HasConversion(
                periods => JsonSerializer.Serialize(periods, JsonSerializerOptions.Web),
                json => JsonSerializer.Deserialize<List<PausedPeriod>>(json, JsonSerializerOptions.Web)!,
                // 依內容比對：預設只看參考，就地修改會漏存，內容沒變的重新指定會多寫一次。
                new ValueComparer<IReadOnlyList<PausedPeriod>>(
                    (left, right) => left!.SequenceEqual(right!),
                    periods => periods.Aggregate(0, (hash, period) => HashCode.Combine(hash, period)),
                    periods => periods.ToList()));
        builder.Property(b => b.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(b => b.Status).IsRequired().HasConversion<string>().HasMaxLength(20);
    }
}
