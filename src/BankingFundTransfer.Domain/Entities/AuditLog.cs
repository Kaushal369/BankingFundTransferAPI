using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Domain.Entities;

public class AuditLog
{
    public ulong Id { get; set; }
    public Guid PublicId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityPublicId { get; set; }
    public ulong? ActorCustomerId { get; set; }
    public AuditActorType ActorType { get; set; } = AuditActorType.CUSTOMER;
    public AuditOutcome Outcome { get; set; } = AuditOutcome.SUCCESS;
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string? CorrelationId { get; set; }
    public string? Metadata { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public Customer? ActorCustomer { get; set; }
}
