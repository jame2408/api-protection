using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class TeamConfiguration : IEntityTypeConfiguration<Team>
{
    public void Configure(EntityTypeBuilder<Team> builder)
    {
        builder.ToTable("Teams");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(t => t.Name).IsRequired().HasMaxLength(200);
        builder.Property(t => t.ConsumerId).IsRequired().HasMaxLength(200);
        builder.Property(t => t.AdminSubjects).HasColumnType("jsonb").IsRequired();
        builder.Property(t => t.CreatedAt).IsRequired();
        builder.HasIndex(t => new { t.TenantId, t.Name }).IsUnique();
        builder.HasIndex(t => new { t.TenantId, t.ConsumerId }).IsUnique();
        builder.Ignore(t => t.DomainEvents);
        // ADR-033 §3: xmin 為樂觀並行權杖。
        builder.Property<uint>("Version").IsRowVersion();
    }
}
