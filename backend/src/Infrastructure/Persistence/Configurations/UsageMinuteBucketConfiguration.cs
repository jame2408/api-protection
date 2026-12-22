using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class UsageMinuteBucketConfiguration : IEntityTypeConfiguration<UsageMinuteBucket>
{
    public void Configure(EntityTypeBuilder<UsageMinuteBucket> builder)
    {
        builder.ToTable("UsageMinuteBuckets");
        builder.HasKey(b => new { b.KeyId, b.MinuteStart });
    }
}
