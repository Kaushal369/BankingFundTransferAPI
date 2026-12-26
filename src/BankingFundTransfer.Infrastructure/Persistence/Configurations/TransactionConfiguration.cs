using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankingFundTransfer.Infrastructure.Persistence.Configurations;

public class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.ToTable("Transactions", t =>
        {
            t.HasCheckConstraint(
                "CK_Transactions_TransactionType",
                "`TransactionType` IN ('TRANSFER','OPENING_BALANCE','DEPOSIT')");
            t.HasCheckConstraint(
                "CK_Transactions_Status",
                "`Status` IN ('PENDING','COMPLETED','FAILED')");
            t.HasCheckConstraint(
                "CK_Transactions_Amount_Positive",
                "`Amount` > 0");
            t.HasCheckConstraint(
                "CK_Transactions_SourceRule",
                "(`TransactionType` = 'TRANSFER' AND `SourceAccountId` IS NOT NULL AND `SourceAccountId` <> `DestinationAccountId`) OR (`TransactionType` = 'OPENING_BALANCE' AND `SourceAccountId` IS NULL AND `Status` = 'COMPLETED') OR (`TransactionType` = 'DEPOSIT' AND `SourceAccountId` IS NULL AND `Status` = 'COMPLETED')");
            t.HasCheckConstraint(
                "CK_Transactions_DepositChannel",
                "`DepositChannel` IS NULL OR `DepositChannel` IN ('CASH','BANK_TRANSFER','CHEQUE','WIRE','ADMIN_ADJUSTMENT')");
            t.HasCheckConstraint(
                "CK_Transactions_DepositFields",
                "(`TransactionType` = 'DEPOSIT' AND `DepositChannel` IS NOT NULL AND `ExternalReference` IS NOT NULL AND `InitiatedByCustomerId` IS NOT NULL) OR (`TransactionType` <> 'DEPOSIT' AND `DepositChannel` IS NULL AND `ExternalReference` IS NULL AND `InitiatedByCustomerId` IS NULL)");
            t.HasCheckConstraint(
                "CK_Transactions_FailureFields",
                "(`Status` = 'FAILED' AND `FailureCode` IS NOT NULL) OR (`Status` <> 'FAILED' AND `FailureCode` IS NULL AND `FailureReason` IS NULL)");
        });

        builder.HasKey(t => t.Id);

        builder.Property(t => t.Id)
            .HasColumnType("bigint unsigned")
            .ValueGeneratedOnAdd();

        builder.Property(t => t.PublicId)
            .HasColumnType("char(36)")
            .IsRequired();

        builder.Property(t => t.ReferenceNumber)
            .HasMaxLength(40)
            .IsRequired();

        builder.Property(t => t.TransactionType)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(TransactionType.TRANSFER)
            .IsRequired();

        builder.Property(t => t.SourceAccountId)
            .HasColumnType("bigint unsigned");

        builder.Property(t => t.DestinationAccountId)
            .HasColumnType("bigint unsigned")
            .IsRequired();

        builder.Property(t => t.Amount)
            .HasColumnType("decimal(18,2)")
            .IsRequired();

        builder.Property(t => t.Currency)
            .HasColumnType("char(3)")
            .IsRequired();

        builder.Property(t => t.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(t => t.DepositChannel)
            .HasConversion<string>()
            .HasMaxLength(30);

        builder.Property(t => t.ExternalReference)
            .HasMaxLength(100);

        builder.Property(t => t.InitiatedByCustomerId)
            .HasColumnType("bigint unsigned");

        builder.Property(t => t.Description)
            .HasMaxLength(255);

        builder.Property(t => t.FailureCode)
            .HasMaxLength(60);

        builder.Property(t => t.FailureReason)
            .HasMaxLength(255);

        builder.Property(t => t.InitiatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.Property(t => t.CompletedAtUtc)
            .HasColumnType("datetime(6)");

        builder.HasOne(t => t.SourceAccount)
            .WithMany(a => a.OutboundTransactions)
            .HasForeignKey(t => t.SourceAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.DestinationAccount)
            .WithMany(a => a.InboundTransactions)
            .HasForeignKey(t => t.DestinationAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.InitiatedByCustomer)
            .WithMany()
            .HasForeignKey(t => t.InitiatedByCustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => t.PublicId)
            .IsUnique()
            .HasDatabaseName("UX_Transactions_PublicId");

        builder.HasIndex(t => t.ReferenceNumber)
            .IsUnique()
            .HasDatabaseName("UX_Transactions_ReferenceNumber");

        builder.HasIndex(t => new { t.DepositChannel, t.ExternalReference })
            .IsUnique()
            .HasDatabaseName("UX_Transactions_DepositChannel_ExternalRef");

        builder.HasIndex(t => t.InitiatedByCustomerId)
            .HasDatabaseName("IX_Transactions_InitiatedByCustomerId");

        builder.HasIndex(t => new { t.SourceAccountId, t.InitiatedAtUtc, t.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("IX_Transactions_Source_Initiated");

        builder.HasIndex(t => new { t.DestinationAccountId, t.InitiatedAtUtc, t.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("IX_Transactions_Dest_Initiated");

        builder.HasIndex(t => new { t.Status, t.InitiatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Transactions_Status_Initiated");
    }
}
