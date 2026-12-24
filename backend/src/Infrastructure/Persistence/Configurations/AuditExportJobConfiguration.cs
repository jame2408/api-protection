using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class AuditExportJobConfiguration : IEntityTypeConfiguration<AuditExportJob>
{
    public void Configure(EntityTypeBuilder<AuditExportJob> builder)
    {
        builder.ToTable("AuditExportJobs");
        builder.HasKey(j => j.Id);
        builder.Property(j => j.Id).ValueGeneratedNever();
        builder.Property(j => j.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(j => j.TimeFrom);
        builder.Property(j => j.TimeTo);
        builder.Property(j => j.Format).HasConversion<string>().HasMaxLength(10);
        // 併發權杖：兩個實例同時處理同一工作時，只有一個能完成並發通知。
        builder.Property(j => j.Status).HasConversion<string>().HasMaxLength(20).IsConcurrencyToken();
        builder.Property(j => j.RequestedBy).IsRequired().HasMaxLength(200);
        builder.Property(j => j.CreatedAt);
        builder.Property(j => j.CompletedAt);
        builder.Property(j => j.FailedAttempts);
        builder.Property(j => j.FailureReason).HasMaxLength(500);
        builder.HasIndex(j => j.CreatedAt, "IX_AuditExportJobs_Pending").HasFilter("\"Status\" = 'Processing'");
    }
}

public class AuditExportChunkConfiguration : IEntityTypeConfiguration<AuditExportChunk>
{
    public void Configure(EntityTypeBuilder<AuditExportChunk> builder)
    {
        builder.ToTable("AuditExportChunks");
        builder.HasKey(c => new { c.FileId, c.Sequence });
        builder.HasOne<AuditExportJob>().WithMany().HasForeignKey(c => c.JobId);
    }
}
