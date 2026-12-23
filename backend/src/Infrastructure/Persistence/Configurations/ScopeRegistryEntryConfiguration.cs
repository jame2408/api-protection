using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class ScopeRegistryEntryConfiguration : IEntityTypeConfiguration<ScopeRegistryEntry>
{
    public void Configure(EntityTypeBuilder<ScopeRegistryEntry> builder)
    {
        builder.ToTable("ScopeRegistry");
        builder.HasKey(s => s.ScopeName);
        builder.Ignore(s => s.DomainEvents);
        builder.Property(s => s.ScopeName).HasMaxLength(ScopeRegistryOptions.MaxNameLength);
        builder.Property(s => s.OwnerTeamId).IsConcurrencyToken();
        // 直接 INSERT 的設定檔 scope 與既有列靠資料庫預設值成為 Approved。
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(20)
            .HasDefaultValue(ScopeStatus.Approved);
        // 核可與拒絕同時發生時只有一個成功（ADR-033 §3）。
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasIndex(s => s.OwnerTeamId);
    }
}
