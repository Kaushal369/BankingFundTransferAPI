using BankingFundTransfer.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankingFundTransfer.Infrastructure.Persistence.Configurations;

public class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens");

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id)
            .HasColumnType("bigint unsigned")
            .ValueGeneratedOnAdd();

        builder.Property(r => r.CustomerId)
            .HasColumnType("bigint unsigned")
            .IsRequired();

        builder.Property(r => r.TokenFamilyId)
            .HasColumnType("char(36)")
            .IsRequired();

        builder.Property(r => r.TokenHash)
            .HasColumnType("char(64)")
            .IsRequired();

        builder.Property(r => r.ExpiresAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.Property(r => r.RevokedAtUtc)
            .HasColumnType("datetime(6)");

        builder.Property(r => r.ReplacedByTokenHash)
            .HasColumnType("char(64)");

        builder.Property(r => r.CreatedByIp)
            .HasMaxLength(64);

        builder.Property(r => r.UserAgent)
            .HasMaxLength(256);

        builder.Property(r => r.CreatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.HasOne(r => r.Customer)
            .WithMany(c => c.RefreshTokens)
            .HasForeignKey(r => r.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => r.TokenHash)
            .IsUnique()
            .HasDatabaseName("UX_RefreshTokens_TokenHash");

        builder.HasIndex(r => new { r.CustomerId, r.RevokedAtUtc, r.ExpiresAtUtc })
            .HasDatabaseName("IX_RefreshTokens_Customer_Active");

        builder.HasIndex(r => r.TokenFamilyId)
            .HasDatabaseName("IX_RefreshTokens_Family");
    }
}
