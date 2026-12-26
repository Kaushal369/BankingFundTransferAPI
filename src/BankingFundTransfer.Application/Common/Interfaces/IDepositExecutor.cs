using BankingFundTransfer.Application.DTOs.Deposits;

namespace BankingFundTransfer.Application.Common.Interfaces;

public interface IDepositExecutor
{
    /// <summary>
    /// TX1: Atomically claims the deposit idempotency key (OperationType = 'DEPOSIT') with a fresh
    /// ProcessingToken lease, or returns replay / mismatch / active in-progress state.
    /// </summary>
    Task<IdempotencyClaimResult> ClaimIdempotencyAsync(
        ulong adminCustomerId,
        string idempotencyKey,
        string requestHash,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// TX2 (bounded retry on 1213/1205) + TX3 (fenced terminal failure persistence with audit logging).
    /// Returns the exact HTTP status code and JSON body to respond with and replay.
    /// </summary>
    Task<DepositExecutionResult> ExecuteFencedDepositAsync(
        ulong adminCustomerId,
        Guid adminPublicId,
        ulong idempotencyRecordId,
        Guid processingToken,
        InitiateDepositRequest request,
        CancellationToken cancellationToken = default);
}
