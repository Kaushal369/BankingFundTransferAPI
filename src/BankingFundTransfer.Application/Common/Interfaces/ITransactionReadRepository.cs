using BankingFundTransfer.Domain.Enums;

namespace BankingFundTransfer.Application.Common.Interfaces;

public sealed record TransactionReadProjection(
    Guid TransactionPublicId,
    string ReferenceNumber,
    TransactionType TransactionType,
    TransactionStatus Status,
    string Direction,
    decimal Amount,
    string Currency,
    string? Description,
    string? CounterpartyName,
    string? CounterpartyAccountNumber,
    decimal? BalanceBefore,
    decimal? BalanceAfter,
    string? FailureReason,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc,
    DepositChannel? DepositChannel = null,
    string? ExternalReference = null);

public sealed record TransactionHistoryFilter(
    ulong AccountId,
    int PageNumber,
    int PageSize,
    DateTime? StartDateUtc,
    DateTime? EndDateUtc,
    TransactionType? TransactionType,
    TransactionStatus? Status);

public interface ITransactionReadRepository
{
    Task<(IReadOnlyList<TransactionReadProjection> Items, int TotalCount)> GetAccountTransactionsAsNoTrackingAsync(
        TransactionHistoryFilter filter,
        CancellationToken cancellationToken = default);

    Task<TransactionReadProjection?> GetOwnedTransactionDetailsAsNoTrackingAsync(
        Guid customerPublicId,
        Guid transactionPublicId,
        CancellationToken cancellationToken = default);
}
