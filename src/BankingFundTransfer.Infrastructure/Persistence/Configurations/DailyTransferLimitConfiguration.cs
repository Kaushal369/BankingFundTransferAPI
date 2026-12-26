using BankingFundTransfer.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankingFundTransfer.Infrastructure.Persistence.Configurations;

public class DailyTransferLimitConfiguration : IEntityTypeConfiguration<DailyTransferLimit>
{
    public void Configure(EntityTypeBuilder<DailyTransferLimit> builder)
    {
        builder.ToTable("DailyTransferLimits", t =>
        {
            t.HasCheckConstraint(
                "CK_DailyTransferLimits_Total_NonNegative",
                "`TotalTransferredAmount` >= 0");
        });

        builder.HasKey(d => d.Id);

        builder.Property(d => d.Id)
            .HasColumnType("bigint unsigned")
            .ValueGeneratedOnAdd();

        builder.Property(d => d.AccountId)
            .HasColumnType("bigint unsigned")
            .IsRequired();

        builder.Property(d => d.TransferDateLocal)
            .HasColumnType("date")
            .IsRequired();

        builder.Property(d => d.TotalTransferredAmount)
            .HasColumnType("decimal(18,2)")
            .HasDefaultValue(0.00m)
            .IsRequired();

        builder.Property(d => d.TransferCount)
            .HasColumnType("int unsigned")
            .HasDefaultValue(0U)
            .IsRequired();

        builder.Property(d => d.UpdatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.HasOne(d => d.Account)
            .WithMany(a => a.DailyTransferLimits)
            .HasForeignKey(d => d.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(d => new { d.AccountId, d.TransferDateLocal })
            .IsUnique()
            .HasDatabaseName("UX_DailyTransferLimits_AccountId_Date");
    }
}
