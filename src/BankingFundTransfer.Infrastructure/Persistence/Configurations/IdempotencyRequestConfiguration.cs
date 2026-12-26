using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankingFundTransfer.Infrastructure.Persistence.Configurations;

public class IdempotencyRequestConfiguration : IEntityTypeConfiguration<IdempotencyRequest>
{
    public void Configure(EntityTypeBuilder<IdempotencyRequest> builder)
    {
        builder.ToTable("IdempotencyRequests", t =>
        {
            t.HasCheckConstraint(
                "CK_Idempotency_OperationType",
                "`OperationType` IN ('TRANSFER','DEPOSIT')");
            t.HasCheckConstraint(
                "CK_Idempotency_Status",
                "`Status` IN ('PROCESSING','COMPLETED','FAILED')");
            t.HasCheckConstraint(
                "CK_Idempotency_TerminalResponse",
                "(`Status` = 'PROCESSING' AND `ProcessingToken` IS NOT NULL AND `ResponseStatusCode` IS NULL AND `ResponseBody` IS NULL) OR (`Status` IN ('COMPLETED','FAILED') AND `ProcessingToken` IS NULL AND `ResponseStatusCode` IS NOT NULL AND `ResponseBody` IS NOT NULL)");
            t.HasCheckConstraint(
                "CK_Idempotency_StatusCodes",
                "(`Status` = 'PROCESSING') OR (`Status` = 'COMPLETED' AND `ResponseStatusCode` = 201 AND `TransactionId` IS NOT NULL) OR (`Status` = 'FAILED' AND `ResponseStatusCode` IN (404, 409, 422))");
        });

        builder.HasKey(i => i.Id);

        builder.Property(i => i.Id)
            .HasColumnType("bigint unsigned")
            .ValueGeneratedOnAdd();

        builder.Property(i => i.CustomerId)
            .HasColumnType("bigint unsigned")
            .IsRequired();

        builder.Property(i => i.OperationType)
            .HasMaxLength(20)
            .HasDefaultValue("TRANSFER")
            .IsRequired();

        builder.Property(i => i.IdempotencyKey)
            .HasMaxLength(128)
            .IsRequired();

        builder.Property(i => i.RequestHash)
            .HasColumnType("char(64)")
            .IsRequired();

        builder.Property(i => i.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(IdempotencyStatus.PROCESSING)
            .IsRequired();

        builder.Property(i => i.ProcessingToken)
            .HasColumnType("char(36)");

        builder.Property(i => i.TransactionId)
            .HasColumnType("bigint unsigned");

        builder.Property(i => i.ResponseStatusCode)
            .HasColumnType("int");

        builder.Property(i => i.ResponseBody)
            .HasColumnType("json");

        builder.Property(i => i.LockedUntilUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.Property(i => i.ExpiresAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.Property(i => i.CreatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.Property(i => i.UpdatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.HasOne(i => i.Customer)
            .WithMany(c => c.IdempotencyRequests)
            .HasForeignKey(i => i.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.Transaction)
            .WithOne(t => t.IdempotencyRequest)
            .HasForeignKey<IdempotencyRequest>(i => i.TransactionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => new { i.CustomerId, i.OperationType, i.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("UX_IdempotencyRequests_Customer_Op_Key");

        builder.HasIndex(i => i.TransactionId)
            .IsUnique()
            .HasDatabaseName("UX_IdempotencyRequests_TransactionId");

        builder.HasIndex(i => i.ExpiresAtUtc)
            .HasDatabaseName("IX_IdempotencyRequests_ExpiresAt");
    }
}
