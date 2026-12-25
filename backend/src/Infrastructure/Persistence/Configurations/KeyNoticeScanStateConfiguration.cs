using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class KeyNoticeScanStateConfiguration : IEntityTypeConfiguration<KeyNoticeScanState>
{
    public void Configure(EntityTypeBuilder<KeyNoticeScanState> builder)
    {
        builder.ToTable("KeyNoticeScanState");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
    }
}
