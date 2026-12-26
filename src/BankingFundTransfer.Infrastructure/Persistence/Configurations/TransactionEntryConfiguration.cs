using BankingFundTransfer.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankingFundTransfer.Infrastructure.Persistence.Configurations;

public class TransactionEntryConfiguration : IEntityTypeConfiguration<TransactionEntry>
{
    public void Configure(EntityTypeBuilder<TransactionEntry> builder)
    {
        builder.ToTable("TransactionEntries", t =>
        {
            t.HasCheckConstraint(
                "CK_TransactionEntries_EntryType",
                "`EntryType` IN ('DEBIT','CREDIT')");
            t.HasCheckConstraint(
                "CK_TransactionEntries_Amount_Positive",
                "`Amount` > 0");
            t.HasCheckConstraint(
                "CK_TransactionEntries_BalanceBefore_NonNegative",
                "`BalanceBefore` >= 0");
            t.HasCheckConstraint(
                "CK_TransactionEntries_BalanceAfter_NonNegative",
                "`BalanceAfter` >= 0");
            t.HasCheckConstraint(
                "CK_TransactionEntries_BalanceMath",
                "(`EntryType` = 'DEBIT' AND `BalanceAfter` = `BalanceBefore` - `Amount`) OR (`EntryType` = 'CREDIT' AND `BalanceAfter` = `BalanceBefore` + `Amount`)");
        });

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .HasColumnType("bigint unsigned")
            .ValueGeneratedOnAdd();

        builder.Property(e => e.TransactionId)
            .HasColumnType("bigint unsigned")
            .IsRequired();

        builder.Property(e => e.AccountId)
            .HasColumnType("bigint unsigned")
            .IsRequired();

        builder.Property(e => e.EntryType)
            .HasConversion<string>()
            .HasMaxLength(10)
            .IsRequired();

        builder.Property(e => e.Amount)
            .HasColumnType("decimal(18,2)")
            .IsRequired();

        builder.Property(e => e.Currency)
            .HasColumnType("char(3)")
            .IsRequired();

        builder.Property(e => e.BalanceBefore)
            .HasColumnType("decimal(18,2)")
            .IsRequired();

        builder.Property(e => e.BalanceAfter)
            .HasColumnType("decimal(18,2)")
            .IsRequired();

        builder.Property(e => e.CreatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.HasOne(e => e.Transaction)
            .WithMany(t => t.Entries)
            .HasForeignKey(e => e.TransactionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Account)
            .WithMany(a => a.TransactionEntries)
            .HasForeignKey(e => e.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.TransactionId, e.EntryType })
            .IsUnique()
            .HasDatabaseName("UX_TransactionEntries_Tx_Type");

        builder.HasIndex(e => new { e.AccountId, e.CreatedAtUtc, e.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("IX_TransactionEntries_Account_Created");
    }
}
