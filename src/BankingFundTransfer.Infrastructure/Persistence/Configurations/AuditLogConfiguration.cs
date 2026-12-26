using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankingFundTransfer.Infrastructure.Persistence.Configurations;

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs", t =>
        {
            t.HasCheckConstraint(
                "CK_AuditLogs_ActorType",
                "`ActorType` IN ('CUSTOMER','ADMIN','SYSTEM')");
            t.HasCheckConstraint(
                "CK_AuditLogs_Outcome",
                "`Outcome` IN ('SUCCESS','FAILURE')");
        });

        builder.HasKey(a => a.Id);

        builder.Property(a => a.Id)
            .HasColumnType("bigint unsigned")
            .ValueGeneratedOnAdd();

        builder.Property(a => a.PublicId)
            .HasColumnType("char(36)")
            .IsRequired();

        builder.Property(a => a.EventType)
            .HasMaxLength(60)
            .IsRequired();

        builder.Property(a => a.EntityType)
            .HasMaxLength(40)
            .IsRequired();

        builder.Property(a => a.EntityPublicId)
            .HasMaxLength(64);

        builder.Property(a => a.ActorCustomerId)
            .HasColumnType("bigint unsigned");

        builder.Property(a => a.ActorType)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(AuditActorType.CUSTOMER)
            .IsRequired();

        builder.Property(a => a.Outcome)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(AuditOutcome.SUCCESS)
            .IsRequired();

        builder.Property(a => a.IpAddress)
            .HasMaxLength(64);

        builder.Property(a => a.UserAgent)
            .HasMaxLength(256);

        builder.Property(a => a.CorrelationId)
            .HasMaxLength(64);

        builder.Property(a => a.Metadata)
            .HasColumnType("json");

        builder.Property(a => a.CreatedAtUtc)
            .HasColumnType("datetime(6)")
            .IsRequired();

        builder.HasOne(a => a.ActorCustomer)
            .WithMany(c => c.AuditLogs)
            .HasForeignKey(a => a.ActorCustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => a.PublicId)
            .IsUnique()
            .HasDatabaseName("UX_AuditLogs_PublicId");

        builder.HasIndex(a => new { a.EventType, a.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_AuditLogs_EventType_Created");

        builder.HasIndex(a => new { a.ActorCustomerId, a.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_AuditLogs_Actor_Created");

        builder.HasIndex(a => new { a.EntityType, a.EntityPublicId, a.CreatedAtUtc })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_AuditLogs_Entity");
    }
}
