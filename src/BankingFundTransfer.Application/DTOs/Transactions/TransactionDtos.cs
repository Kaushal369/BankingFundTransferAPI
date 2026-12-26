namespace BankingFundTransfer.Application.DTOs.Transactions;

public sealed record TransactionHistoryQuery(
    int PageNumber = 1,
    int PageSize = 20,
    DateTime? StartDate = null,
    DateTime? EndDate = null,
    string? TransactionType = null,
    string? Status = null);

public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int PageNumber,
    int PageSize,
    int TotalCount,
    int TotalPages,
    bool HasPreviousPage,
    bool HasNextPage);

public sealed record TransactionHistoryItemResponse
{
    public Guid TransactionId { get; init; }
    public string ReferenceNumber { get; init; } = string.Empty;
    public string TransactionType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Direction { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string Currency { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? CounterpartyName { get; init; }
    public string? CounterpartyMaskedAccountNumber { get; init; }
    public decimal? BalanceBefore { get; init; }
    public decimal? BalanceAfter { get; init; }
    public string? FailureReason { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public string? DepositChannel { get; init; }
    public string? ExternalReference { get; init; }
}

public sealed record TransactionDetailsResponse
{
    public Guid TransactionId { get; init; }
    public string ReferenceNumber { get; init; } = string.Empty;
    public string TransactionType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Direction { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string Currency { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? CounterpartyName { get; init; }
    public string? CounterpartyMaskedAccountNumber { get; init; }
    public decimal? BalanceBefore { get; init; }
    public decimal? BalanceAfter { get; init; }
    public string? FailureReason { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public string? DepositChannel { get; init; }
    public string? ExternalReference { get; init; }
}
