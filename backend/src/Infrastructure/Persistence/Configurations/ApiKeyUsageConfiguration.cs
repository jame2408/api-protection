using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class ApiKeyUsageConfiguration : IEntityTypeConfiguration<ApiKeyUsage>
{
    public void Configure(EntityTypeBuilder<ApiKeyUsage> builder)
    {
        builder.ToTable("ApiKeyUsage");
        builder.HasKey(u => u.KeyId);
        builder.Property(u => u.KeyId).ValueGeneratedNever();
        builder.Property(u => u.LastUsedAt).IsRequired();
    }
}
