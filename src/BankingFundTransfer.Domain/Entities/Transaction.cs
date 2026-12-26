using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Domain.Entities;

public class Transaction
{
    public ulong Id { get; set; }
    public Guid PublicId { get; set; }
    public string ReferenceNumber { get; set; } = string.Empty;
    public TransactionType TransactionType { get; set; } = TransactionType.TRANSFER;

    /// <summary>
    /// Nullable for single-sided dev-seed OPENING_BALANCE and Admin-initiated DEPOSIT records.
    /// A separate treasury/clearing GL counterpart account is outside the current project scope.
    /// </summary>
    public ulong? SourceAccountId { get; set; }

    public ulong DestinationAccountId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "INR";
    public TransactionStatus Status { get; set; }
    public DepositChannel? DepositChannel { get; set; }
    public string? ExternalReference { get; set; }
    public ulong? InitiatedByCustomerId { get; set; }
    public string? Description { get; set; }
    public string? FailureCode { get; set; }
    public string? FailureReason { get; set; }
    public DateTime InitiatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }

    public Account? SourceAccount { get; set; }
    public Account DestinationAccount { get; set; } = null!;
    public Customer? InitiatedByCustomer { get; set; }
    public ICollection<TransactionEntry> Entries { get; set; } = new List<TransactionEntry>();
    public IdempotencyRequest? IdempotencyRequest { get; set; }
}
