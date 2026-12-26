using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Domain.Entities;

public class TransactionEntry
{
    public ulong Id { get; set; }
    public ulong TransactionId { get; set; }
    public ulong AccountId { get; set; }
    public EntryType EntryType { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "INR";
    public decimal BalanceBefore { get; set; }
    public decimal BalanceAfter { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public Transaction Transaction { get; set; } = null!;
    public Account Account { get; set; } = null!;
}
