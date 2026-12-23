using System.Text.Json;
using System.Text.Json.Serialization;
using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class DetectionRuleConfiguration : IEntityTypeConfiguration<DetectionRule>
{
    private static readonly JsonSerializerOptions ConditionOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public void Configure(EntityTypeBuilder<DetectionRule> builder)
    {
        builder.ToTable("DetectionRules");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Name).IsRequired().HasMaxLength(200);
        builder.HasIndex(r => r.Name).IsUnique();
        builder.Property(r => r.Condition)
            .HasColumnType("jsonb")
            .IsRequired()
            .HasConversion(
                condition => JsonSerializer.Serialize(condition, ConditionOptions),
                json => JsonSerializer.Deserialize<RuleCondition>(json, ConditionOptions)!);
        builder.Property(r => r.Action).IsRequired().HasConversion<string>().HasMaxLength(20);
        // ADR-033 §3: xmin 為樂觀並行權杖。
        builder.Property<uint>("Version").IsRowVersion();
    }
}
