using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankingFundTransfer.Infrastructure.Persistence.Configurations;

public class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers", t =>
        {
            t.HasCheckConstraint(
                "CK_Customers_Role",
                "`Role` IN ('CUSTOMER','ADMIN')");
            t.HasCheckConstraint(
                "CK_Customers_Status",
                "`Status` IN ('ACTIVE','SUSPENDED','CLOSED')");
        });

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Id)
            .HasColumnType("bigint unsigned")
            .ValueGeneratedOnAdd();

        builder.Property(c => c.PublicId)
            .HasColumnType("char(36)")
            .IsRequired();

        builder.Property(c => c.FullName)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(c => c.Email)
            .HasMaxLength(254)
            .IsRequired();

        builder.Property(c => c.PhoneNumber)
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(c => c.PasswordHash)
            .HasMaxLength(512)
            .IsRequired();

        builder.Property(c => c.Role)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(CustomerRole.CUSTOMER)
            .IsRequired();

        builder.Property(c => c.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(CustomerStatus.ACTIVE)
            .IsRequired();

        builder.Property(c => c.CreatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.Property(c => c.UpdatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.HasIndex(c => c.PublicId)
            .IsUnique()
            .HasDatabaseName("UX_Customers_PublicId");

        builder.HasIndex(c => c.Email)
            .IsUnique()
            .HasDatabaseName("UX_Customers_Email");

        builder.HasIndex(c => c.PhoneNumber)
            .IsUnique()
            .HasDatabaseName("UX_Customers_PhoneNumber");
    }
}
