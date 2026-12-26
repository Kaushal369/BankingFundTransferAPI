using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Domain.Entities;

public class Account
{
    public ulong Id { get; set; }
    public Guid PublicId { get; set; }
    public ulong CustomerId { get; set; }
    public string AccountNumber { get; set; } = string.Empty;
    public AccountType AccountType { get; set; } = AccountType.SAVINGS;
    public string Currency { get; set; } = "INR";
    public decimal AvailableBalance { get; set; }
    public decimal DailyTransferLimitAmount { get; set; }
    public AccountStatus Status { get; set; } = AccountStatus.ACTIVE;
    public ulong Version { get; set; } = 1;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public Customer Customer { get; set; } = null!;
    public ICollection<DailyTransferLimit> DailyTransferLimits { get; set; } = new List<DailyTransferLimit>();
    public ICollection<Transaction> OutboundTransactions { get; set; } = new List<Transaction>();
    public ICollection<Transaction> InboundTransactions { get; set; } = new List<Transaction>();
    public ICollection<TransactionEntry> TransactionEntries { get; set; } = new List<TransactionEntry>();

    public bool CanSendTransfer() => Status == AccountStatus.ACTIVE;

    public bool CanReceiveTransfer() => Status is AccountStatus.ACTIVE or AccountStatus.DEBIT_FROZEN;

    public bool CanReceiveDeposit() => CanReceiveTransfer();
}
