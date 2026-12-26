namespace BankingFundTransfer.Application.DTOs.Accounts;

public sealed record AccountListQuery(string? Status);

public sealed record AccountSummaryResponse
{
    public Guid AccountId { get; init; }
    public string MaskedAccountNumber { get; init; } = string.Empty;
    public string AccountType { get; init; } = string.Empty;
    public string Currency { get; init; } = string.Empty;
    public decimal AvailableBalance { get; init; }
    public string Status { get; init; } = string.Empty;
}

public sealed record AccountDetailsResponse
{
    public Guid AccountId { get; init; }
    public string AccountNumber { get; init; } = string.Empty;
    public string AccountType { get; init; } = string.Empty;
    public string Currency { get; init; } = string.Empty;
    public decimal AvailableBalance { get; init; }
    public decimal DailyTransferLimitAmount { get; init; }
    public decimal DailyUsedAmount { get; init; }
    public decimal DailyRemainingAmount { get; init; }
    public DateOnly BusinessDateIst { get; init; }
    public DateTime LimitResetsAtUtc { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime CreatedAtUtc { get; init; }
}

public sealed record AccountBalanceResponse
{
    public Guid AccountId { get; init; }
    public string Currency { get; init; } = string.Empty;
    public decimal AvailableBalance { get; init; }
    public decimal DailyTransferLimitAmount { get; init; }
    public decimal DailyUsedAmount { get; init; }
    public decimal DailyRemainingAmount { get; init; }
    public DateOnly BusinessDateIst { get; init; }
    public DateTime LimitResetsAtUtc { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime AsOfUtc { get; init; }
}
