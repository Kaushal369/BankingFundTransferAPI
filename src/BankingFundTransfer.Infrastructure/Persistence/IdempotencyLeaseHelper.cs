using System.Data;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BankingFundTransfer.Infrastructure.Persistence;

internal static class IdempotencyLeaseHelper
{
    public const string TransferOperation = "TRANSFER";
    public const string DepositOperation = "DEPOSIT";

    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetentionDuration = TimeSpan.FromDays(7);

    public static async Task<IdempotencyClaimResult> ClaimAsync(
        BankingDbContext dbContext,
        ulong customerId,
        string operationType,
        string idempotencyKey,
        string requestHash,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var processingToken = Guid.NewGuid();
        var lockedUntilUtc = nowUtc.Add(LeaseDuration);
        var expiresAtUtc = nowUtc.Add(RetentionDuration);

        // TX1: Claim new idempotency key with fresh ProcessingToken lease.
        try
        {
            await using var tx1 = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            var claim = new IdempotencyRequest
            {
                CustomerId = customerId,
                OperationType = operationType,
                IdempotencyKey = idempotencyKey,
                RequestHash = requestHash,
                Status = IdempotencyStatus.PROCESSING,
                ProcessingToken = processingToken,
                LockedUntilUtc = lockedUntilUtc,
                ExpiresAtUtc = expiresAtUtc,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };

            dbContext.IdempotencyRequests.Add(claim);
            await dbContext.SaveChangesAsync(cancellationToken);
            await tx1.CommitAsync(cancellationToken);

            return new IdempotencyClaimResult(
                IdempotencyClaimOutcome.Claimed,
                IdempotencyRecordId: claim.Id,
                ProcessingToken: processingToken);
        }
        catch (Exception ex) when (TransientDbRetryHelper.IsDuplicateKeyError(ex))
        {
            dbContext.ChangeTracker.Clear();
        }

        // Duplicate key (1062): inspect existing record scoped to (CustomerId, OperationType, IdempotencyKey).
        var existing = await dbContext.IdempotencyRequests
            .AsNoTracking()
            .FirstOrDefaultAsync(
                i => i.CustomerId == customerId &&
                     i.OperationType == operationType &&
                     i.IdempotencyKey == idempotencyKey,
                cancellationToken);

        if (existing is null)
        {
            return new IdempotencyClaimResult(IdempotencyClaimOutcome.InProgress);
        }

        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new IdempotencyClaimResult(IdempotencyClaimOutcome.HashMismatch);
        }

        if (existing.Status is IdempotencyStatus.COMPLETED or IdempotencyStatus.FAILED)
        {
            return new IdempotencyClaimResult(
                IdempotencyClaimOutcome.Replay,
                CachedStatusCode: existing.ResponseStatusCode,
                CachedResponseBody: existing.ResponseBody);
        }

        if (existing.LockedUntilUtc > nowUtc)
        {
            return new IdempotencyClaimResult(IdempotencyClaimOutcome.InProgress);
        }

        // Lease expired: attempt atomic fenced takeover with a brand-new ProcessingToken.
        var takeoverToken = Guid.NewGuid();
        var takeoverLockedUntil = nowUtc.Add(LeaseDuration);
        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $@"UPDATE `IdempotencyRequests`
               SET `ProcessingToken` = {takeoverToken},
                   `LockedUntilUtc` = {takeoverLockedUntil},
                   `UpdatedAtUtc` = {nowUtc}
               WHERE `Id` = {existing.Id}
                 AND `Status` = 'PROCESSING'
                 AND `LockedUntilUtc` <= {nowUtc}",
            cancellationToken);

        if (affected == 1)
        {
            return new IdempotencyClaimResult(
                IdempotencyClaimOutcome.Claimed,
                IdempotencyRecordId: existing.Id,
                ProcessingToken: takeoverToken);
        }

        // Another worker won the race — re-read once to return winner's terminal result or 409.
        var winner = await ReadWinnerOutcomeAsync(dbContext, existing.Id, cancellationToken);
        if (winner.IsTerminal)
        {
            return new IdempotencyClaimResult(
                IdempotencyClaimOutcome.Replay,
                CachedStatusCode: winner.StatusCode,
                CachedResponseBody: winner.ResponseBody);
        }

        return new IdempotencyClaimResult(IdempotencyClaimOutcome.InProgress);
    }

    public static async Task<int> TryCompleteFencedAsync(
        BankingDbContext dbContext,
        ulong idempotencyRecordId,
        Guid processingToken,
        ulong transactionId,
        int statusCode,
        string responseJson,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        return await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $@"UPDATE `IdempotencyRequests`
               SET `Status` = 'COMPLETED',
                   `TransactionId` = {transactionId},
                   `ResponseStatusCode` = {statusCode},
                   `ResponseBody` = {responseJson},
                   `ProcessingToken` = NULL,
                   `UpdatedAtUtc` = {nowUtc}
               WHERE `Id` = {idempotencyRecordId}
                 AND `Status` = 'PROCESSING'
                 AND `ProcessingToken` = {processingToken}",
            cancellationToken);
    }

    public static async Task<int> TryFailFencedAsync(
        BankingDbContext dbContext,
        ulong idempotencyRecordId,
        Guid processingToken,
        ulong? failedTransactionId,
        int statusCode,
        string responseJson,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        return await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $@"UPDATE `IdempotencyRequests`
               SET `Status` = 'FAILED',
                   `TransactionId` = {failedTransactionId},
                   `ResponseStatusCode` = {statusCode},
                   `ResponseBody` = {responseJson},
                   `ProcessingToken` = NULL,
                   `UpdatedAtUtc` = {nowUtc}
               WHERE `Id` = {idempotencyRecordId}
                 AND `Status` = 'PROCESSING'
                 AND `ProcessingToken` = {processingToken}",
            cancellationToken);
    }

    public static async Task TryReleaseLeaseAsync(
        BankingDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        ulong idempotencyRecordId,
        Guid processingToken,
        CancellationToken cancellationToken)
    {
        try
        {
            var nowUtc = dateTimeProvider.UtcNow;
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE `IdempotencyRequests`
                   SET `LockedUntilUtc` = {nowUtc},
                       `UpdatedAtUtc` = {nowUtc}
                   WHERE `Id` = {idempotencyRecordId}
                     AND `Status` = 'PROCESSING'
                     AND `ProcessingToken` = {processingToken}",
                cancellationToken);
        }
        catch
        {
            // If release itself fails transiently, LockedUntilUtc will still expire naturally.
        }
    }

    public static async Task<(bool IsTerminal, int? StatusCode, string? ResponseBody)> ReadWinnerOutcomeAsync(
        BankingDbContext dbContext,
        ulong idempotencyRecordId,
        CancellationToken cancellationToken)
    {
        var winner = await dbContext.IdempotencyRequests
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == idempotencyRecordId, cancellationToken);

        if (winner is not null && winner.Status is IdempotencyStatus.COMPLETED or IdempotencyStatus.FAILED)
        {
            return (true, winner.ResponseStatusCode, winner.ResponseBody);
        }

        return (false, null, null);
    }
}
