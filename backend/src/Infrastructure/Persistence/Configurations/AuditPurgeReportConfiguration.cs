using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class AuditPurgeReportConfiguration : IEntityTypeConfiguration<AuditPurgeReport>
{
    public void Configure(EntityTypeBuilder<AuditPurgeReport> builder)
    {
        builder.ToTable("AuditPurgeReports");
        builder.HasKey(r => r.EventId);
        builder.Property(r => r.EventId).ValueGeneratedNever();
    }
}
