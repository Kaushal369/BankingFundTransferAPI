using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Domain.Entities;

public class IdempotencyRequest
{
    public ulong Id { get; set; }
    public ulong CustomerId { get; set; }
    public string OperationType { get; set; } = "TRANSFER";
    public string IdempotencyKey { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public IdempotencyStatus Status { get; set; } = IdempotencyStatus.PROCESSING;

    /// <summary>
    /// Ownership/fencing token (UUIDv4) required while PROCESSING; cleared on terminal completion/failure.
    /// </summary>
    public Guid? ProcessingToken { get; set; }

    public ulong? TransactionId { get; set; }
    public int? ResponseStatusCode { get; set; }
    public string? ResponseBody { get; set; }
    public DateTime LockedUntilUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public Customer Customer { get; set; } = null!;
    public Transaction? Transaction { get; set; }
}
