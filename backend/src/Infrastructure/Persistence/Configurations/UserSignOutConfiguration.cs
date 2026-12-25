using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApiKeyManagement.Infrastructure.Persistence.Configurations;

public class UserSignOutConfiguration : IEntityTypeConfiguration<UserSignOut>
{
    public void Configure(EntityTypeBuilder<UserSignOut> builder)
    {
        builder.ToTable("SignedOutUsers");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).HasColumnName("Subject").HasMaxLength(200);
        builder.HasIndex(u => u.RevokedBefore);
        builder.Ignore(u => u.DomainEvents);
    }
}
