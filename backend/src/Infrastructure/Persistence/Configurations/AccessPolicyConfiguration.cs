using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class AccessPolicyConfiguration
    : IEntityTypeConfiguration<ApiKeyManagement.AccessPolicy.Domain.AccessPolicy>
{
    public void Configure(
        EntityTypeBuilder<ApiKeyManagement.AccessPolicy.Domain.AccessPolicy> builder)
    {
        builder.ToTable("AccessPolicies");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.KeyId).IsRequired();
        builder.Property(p => p.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(p => p.CreatedAt).IsRequired();
        builder.Property(p => p.IpAllowlist).HasColumnType("jsonb").IsRequired();
        builder.ComplexProperty(p => p.RateLimitConfig, config =>
        {
            config.Property(c => c.QuotaLimit).HasColumnName("QuotaLimit");
            config.Property(c => c.QuotaPeriod).HasColumnName("QuotaPeriod").HasMaxLength(10);
            config.Property(c => c.RateLimit).HasColumnName("RateLimit");
            config.Property(c => c.BurstLimit).HasColumnName("BurstLimit");
        });
        builder.HasIndex(p => p.KeyId).IsUnique();
        builder.Ignore(p => p.DomainEvents);
        // ADR-033 §3: xmin 為樂觀並行權杖。
        builder.Property<uint>("Version").IsRowVersion();
    }
}
