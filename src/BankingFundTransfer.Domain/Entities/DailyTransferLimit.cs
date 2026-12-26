namespace BankingFundTransfer.Domain.Entities;

public class DailyTransferLimit
{
    public ulong Id { get; set; }
    public ulong AccountId { get; set; }

    /// <summary>
    /// Business date in Asia/Kolkata (IST) timezone used for daily transfer limit reset.
    /// </summary>
    public DateOnly TransferDateLocal { get; set; }

    public decimal TotalTransferredAmount { get; set; }
    public uint TransferCount { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public Account Account { get; set; } = null!;
}
