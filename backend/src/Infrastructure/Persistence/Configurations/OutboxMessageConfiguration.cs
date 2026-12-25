using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");
        // EF 依主鍵排序同一批 INSERT：主鍵用 Sequence 才能保住事件發出順序（EventId 是隨機值）。
        builder.HasKey(o => o.Sequence);
        builder.HasIndex(o => o.EventId).IsUnique();
        builder.Property(o => o.EventType).IsRequired().HasMaxLength(200);
        builder.Property(o => o.AggregateId).IsRequired().HasMaxLength(200);
        builder.Property(o => o.OccurredAt).IsRequired();
        builder.Property(o => o.Payload)
            .HasColumnType("jsonb")
            .IsRequired();
        builder.Property(o => o.CreatedAt).IsRequired();
        builder.Property(o => o.Sequence).UseIdentityByDefaultColumn();
        builder.Property(o => o.AggregateType).HasMaxLength(200);
        builder.Property(o => o.TenantId).HasMaxLength(200);
        builder.Property(o => o.Actor).HasColumnType("jsonb");
        builder.Property(o => o.Context).HasColumnType("jsonb");
        // Relay 只掃未送出且未進死信的列。
        builder.HasIndex(o => o.Sequence, "IX_OutboxMessages_Pending")
            .HasFilter("\"ProcessedAt\" IS NULL AND \"DeadLetteredAt\" IS NULL");
        // 指標要看所有未送出的列（含死信），不能掃到保留中的已送出列。
        builder.HasIndex(o => o.Sequence, "IX_OutboxMessages_Unsent")
            .HasFilter("\"ProcessedAt\" IS NULL");
    }
}
