using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        // 兩種憑證的欄位組合由資料庫保證（ADR-037 §1）：簽章金鑰不可能帶著可當 bearer 用的雜湊。
        builder.ToTable("ApiKeys", table => table.HasCheckConstraint(
            "CK_ApiKeys_Credential",
            """
            ("CredentialType" = 'Bearer' AND "KeyHash" IS NOT NULL AND "KeyPrefix" IS NOT NULL
                AND "PublicKeySpki" IS NULL AND "PublicKeyThumbprint" IS NULL)
            OR ("CredentialType" = 'Signature' AND "KeyHash" IS NULL AND "KeyPrefix" IS NULL AND "KeyLastFour" IS NULL
                AND "PublicKeySpki" IS NOT NULL AND "PublicKeyThumbprint" IS NOT NULL)
            """));
        builder.HasKey(k => k.Id);
        builder.Property(k => k.ConsumerId).IsRequired().HasMaxLength(200);
        builder.Property(k => k.TenantId).IsRequired().HasMaxLength(200);
        builder.Property(k => k.Name).IsRequired().HasMaxLength(200);
        builder.Property(k => k.Environment).IsRequired().HasMaxLength(50);
        builder.Property(k => k.Status).IsRequired().HasConversion<string>();
        builder.Property(k => k.CredentialType).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(k => k.KeyPrefix).HasMaxLength(100);
        builder.Property(k => k.KeyHash).HasMaxLength(200);
        builder.Property(k => k.PepperVersion).HasMaxLength(16);
        builder.Property(k => k.PublicKeyThumbprint).HasMaxLength(43);
        // 含已撤銷的金鑰：同一租戶不能再次登記同一把公鑰。
        builder.HasIndex(k => new { k.TenantId, k.PublicKeyThumbprint }).IsUnique();
        builder.Property(k => k.KeyLastFour).HasMaxLength(4);
        builder.Property(k => k.PolicyId).IsRequired();
        builder.Property(k => k.CreatedAt).IsRequired();
        builder.Property(k => k.ExpiresAt).IsRequired();
        builder.Property(k => k.GrantId);
        builder.HasIndex(k => k.GrantId);
        builder.Property(k => k.SuccessorKeyId);
        builder.Property(k => k.PredecessorKeyId);
        builder.Property(k => k.GraceDeadline);
        builder.Property(k => k.LockRuleId).HasMaxLength(200);
        // 只屬於事件信封，不是領域狀態，所以用 shadow property。
        builder.Property<Guid?>(AppDbContext.RotationCorrelationId);

        // Scopes stored as JSON array
        builder.Property(k => k.Scopes)
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Ignore(k => k.DomainEvents);

        builder.HasIndex(k => new { k.ConsumerId, k.Environment, k.TenantId, k.Status });
        builder.HasIndex(k => new { k.Name, k.ConsumerId, k.Environment, k.TenantId });

        // ADR-017 Rule 6(a): KeyHash is deterministic (HMAC-SHA256 + global pepper), so a unique
        // index turns validation's hash lookup (KeyValidationReader) into an O(1)
        // equality query instead of a per-key-prefix scan.
        builder.HasIndex(k => k.KeyHash).IsUnique();

        // ADR-033 §3: xmin 為樂觀並行權杖，同時的狀態轉換不會互相覆蓋。
        builder.Property<uint>("Version").IsRowVersion();

        // 名稱唯一性的並行後盾。只含 Active：輪替時新舊金鑰同名，舊鍵已是 Rotating。
        builder.HasIndex(k => new { k.TenantId, k.ConsumerId, k.Environment, k.Name }, "IX_ApiKeys_ActiveName")
            .IsUnique()
            .HasFilter("\"Status\" = 'Active'");
    }
}
