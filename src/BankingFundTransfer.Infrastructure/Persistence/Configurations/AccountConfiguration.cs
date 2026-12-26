using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankingFundTransfer.Infrastructure.Persistence.Configurations;

public class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("Accounts", t =>
        {
            t.HasCheckConstraint(
                "CK_Accounts_AccountType",
                "`AccountType` IN ('SAVINGS','CHECKING')");
            t.HasCheckConstraint(
                "CK_Accounts_Status",
                "`Status` IN ('PENDING_ACTIVATION','ACTIVE','DEBIT_FROZEN','FULL_FROZEN','CLOSED')");
            t.HasCheckConstraint(
                "CK_Accounts_AvailableBalance_NonNegative",
                "`AvailableBalance` >= 0");
            t.HasCheckConstraint(
                "CK_Accounts_DailyLimit_NonNegative",
                "`DailyTransferLimitAmount` >= 0");
        });

        builder.HasKey(a => a.Id);

        builder.Property(a => a.Id)
            .HasColumnType("bigint unsigned")
            .ValueGeneratedOnAdd();

        builder.Property(a => a.PublicId)
            .HasColumnType("char(36)")
            .IsRequired();

        builder.Property(a => a.CustomerId)
            .HasColumnType("bigint unsigned")
            .IsRequired();

        builder.Property(a => a.AccountNumber)
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(a => a.AccountType)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(AccountType.SAVINGS)
            .IsRequired();

        builder.Property(a => a.Currency)
            .HasColumnType("char(3)")
            .HasDefaultValue("INR")
            .IsRequired();

        builder.Property(a => a.AvailableBalance)
            .HasColumnType("decimal(18,2)")
            .HasDefaultValue(0.00m)
            .IsRequired();

        builder.Property(a => a.DailyTransferLimitAmount)
            .HasColumnType("decimal(18,2)")
            .HasDefaultValue(200000.00m)
            .IsRequired();

        builder.Property(a => a.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValueSql("'ACTIVE'")
            .ValueGeneratedNever()
            .IsRequired();

        builder.Property(a => a.Version)
            .HasColumnType("bigint unsigned")
            .HasDefaultValue(1UL)
            .IsConcurrencyToken()
            .IsRequired();

        builder.Property(a => a.CreatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.Property(a => a.UpdatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.HasOne(a => a.Customer)
            .WithMany(c => c.Accounts)
            .HasForeignKey(a => a.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => a.PublicId)
            .IsUnique()
            .HasDatabaseName("UX_Accounts_PublicId");

        builder.HasIndex(a => a.AccountNumber)
            .IsUnique()
            .HasDatabaseName("UX_Accounts_AccountNumber");

        builder.HasIndex(a => new { a.CustomerId, a.Status })
            .HasDatabaseName("IX_Accounts_CustomerId_Status");
    }
}
