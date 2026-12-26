using BankingFundTransfer.Application.DTOs.Transfers;

namespace BankingFundTransfer.Application.Common.Interfaces;

public sealed record IdempotencyClaimResult(
    IdempotencyClaimOutcome Outcome,
    ulong IdempotencyRecordId = 0,
    Guid ProcessingToken = default,
    int? CachedStatusCode = null,
    string? CachedResponseBody = null);

public enum IdempotencyClaimOutcome
{
    Claimed,
    Replay,
    HashMismatch,
    InProgress
}

public interface ITransferExecutor
{
    /// <summary>
    /// TX1: Atomically claims the idempotency key with a fresh ProcessingToken lease,
    /// or returns replay / mismatch / active in-progress state.
    /// </summary>
    Task<IdempotencyClaimResult> ClaimIdempotencyAsync(
        ulong customerId,
        string idempotencyKey,
        string requestHash,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// TX2 (bounded retry on 1213/1205) + TX3 (fenced terminal failure persistence).
    /// Returns the exact HTTP status code and JSON body to respond with and replay.
    /// </summary>
    Task<TransferExecutionResult> ExecuteFencedTransferAsync(
        ulong customerId,
        ulong idempotencyRecordId,
        Guid processingToken,
        InitiateTransferRequest request,
        CancellationToken cancellationToken = default);
}
