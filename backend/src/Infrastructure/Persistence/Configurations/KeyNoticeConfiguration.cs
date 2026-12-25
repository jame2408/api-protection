using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class KeyNoticeConfiguration : IEntityTypeConfiguration<KeyNotice>
{
    public void Configure(EntityTypeBuilder<KeyNotice> builder)
    {
        builder.ToTable("KeyNotices");
        builder.HasKey(n => n.KeyId);
        builder.Property(n => n.KeyId).ValueGeneratedNever();
    }
}
