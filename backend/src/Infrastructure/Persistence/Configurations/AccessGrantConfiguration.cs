using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class AccessGrantConfiguration : IEntityTypeConfiguration<AccessGrant>
{
    public void Configure(EntityTypeBuilder<AccessGrant> builder)
    {
        builder.ToTable("AccessGrants");
        builder.HasKey(g => g.Id);
        builder.Property(g => g.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(g => g.ConsumerId).IsRequired().HasMaxLength(200);
        builder.Property(g => g.Status).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(g => g.Scopes).HasColumnType("jsonb").IsRequired();
        builder.Property(g => g.PendingScopes).HasColumnType("jsonb");
        builder.Property(g => g.Justification).IsRequired().HasMaxLength(1000);
        builder.Property(g => g.DecisionReason).HasMaxLength(1000);
        builder.Property(g => g.CreatedAt).IsRequired();
        builder.Property(g => g.UpdatedAt).IsRequired();
        builder.Ignore(g => g.DomainEvents);
        // ADR-033 §3: xmin 為樂觀並行權杖，兩人同時裁決只有一個成功。
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasIndex(g => new { g.TenantId, g.CreatedAt, g.Id });
        // INV-6 的並行後盾。
        builder.HasIndex(g => new { g.ProviderTeamId, g.ConsumerTeamId }, "IX_AccessGrants_OpenPair")
            .IsUnique()
            .HasFilter("\"Status\" IN ('Requested', 'Active')");
    }
}
