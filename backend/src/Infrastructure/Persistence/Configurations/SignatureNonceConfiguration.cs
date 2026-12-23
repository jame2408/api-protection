using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class SignatureNonceConfiguration : IEntityTypeConfiguration<SignatureNonce>
{
    public void Configure(EntityTypeBuilder<SignatureNonce> builder)
    {
        builder.ToTable("SignatureNonces");
        builder.HasKey(n => new { n.KeyId, n.Nonce });
        builder.Property(n => n.Nonce).HasMaxLength(128);
        builder.HasIndex(n => n.ExpiresAt);
    }
}
