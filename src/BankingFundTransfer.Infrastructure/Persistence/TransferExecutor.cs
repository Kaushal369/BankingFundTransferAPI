using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Transfers;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Domain.Helpers;
using Microsoft.EntityFrameworkCore;

namespace BankingFundTransfer.Infrastructure.Persistence;

public sealed class TransferExecutor : ITransferExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly BankingDbContext _dbContext;
    private readonly IDateTimeProvider _dateTimeProvider;

    public TransferExecutor(BankingDbContext dbContext, IDateTimeProvider dateTimeProvider)
    {
        _dbContext = dbContext;
        _dateTimeProvider = dateTimeProvider;
    }

    public Task<IdempotencyClaimResult> ClaimIdempotencyAsync(
        ulong customerId,
        string idempotencyKey,
        string requestHash,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
        => IdempotencyLeaseHelper.ClaimAsync(
            _dbContext,
            customerId,
            IdempotencyLeaseHelper.TransferOperation,
            idempotencyKey,
            requestHash,
            nowUtc,
            cancellationToken);

    public async Task<TransferExecutionResult> ExecuteFencedTransferAsync(
        ulong customerId,
        ulong idempotencyRecordId,
        Guid processingToken,
        InitiateTransferRequest request,
        CancellationToken cancellationToken = default)
    {
        var destAccountNumber = request.DestinationAccountNumber.Trim();
        var currency = request.Currency.Trim().ToUpperInvariant();
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        var amount = request.Amount;

        try
        {
            return await TransientDbRetryHelper.ExecuteWithRetryAsync(
                (_, ct) => ExecuteTx2AttemptAsync(
                    customerId,
                    idempotencyRecordId,
                    processingToken,
                    destAccountNumber,
                    amount,
                    currency,
                    description,
                    ct),
                TransientDbRetryHelper.IsRetryableMySqlError,
                TransientDbRetryHelper.DefaultMaxAttempts,
                delayProvider: null,
                cancellationToken);
        }
        catch (Exception ex) when (TransientDbRetryHelper.IsRetryableMySqlError(ex))
        {
            _dbContext.ChangeTracker.Clear();
            // Fenced lease release: keep Status = PROCESSING and ProcessingToken non-null
            // (satisfies CK_Idempotency_TerminalResponse) while expiring the lease immediately
            // so the caller can safely retry with the SAME Idempotency-Key.
            await IdempotencyLeaseHelper.TryReleaseLeaseAsync(
                _dbContext,
                _dateTimeProvider,
                idempotencyRecordId,
                processingToken,
                cancellationToken);

            return TransferService.BuildProblemResult(
                503,
                "TRANSFER_TEMPORARILY_UNAVAILABLE",
                "The transfer could not be completed due to temporary database contention. Please retry with the same Idempotency-Key.",
                isReplay: false);
        }
    }

    private async Task<TransferExecutionResult> ExecuteTx2AttemptAsync(
        ulong customerId,
        ulong idempotencyRecordId,
        Guid processingToken,
        string destAccountNumber,
        decimal amount,
        string currency,
        string? description,
        CancellationToken cancellationToken)
    {
        _dbContext.ChangeTracker.Clear();
        var nowUtc = _dateTimeProvider.UtcNow;
        var istBusinessDate = _dateTimeProvider.ToBusinessDate(nowUtc);

        await using var tx2 = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            // Step 4: Resolve source account strictly from authenticated customerId (never from request).
            var sourceLookup = await _dbContext.Accounts
                .AsNoTracking()
                .Where(a => a.CustomerId == customerId)
                .OrderBy(a => a.Id)
                .Select(a => new { a.Id })
                .FirstOrDefaultAsync(cancellationToken);

            if (sourceLookup is null)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId,
                    processingToken,
                    statusCode: 404,
                    errorCode: "SOURCE_ACCOUNT_NOT_FOUND",
                    detail: "No source account was found for the authenticated customer.",
                    sourceAccountId: null,
                    destAccountId: null,
                    amount: amount,
                    currency: currency,
                    description: description,
                    nowUtc: nowUtc,
                    cancellationToken: cancellationToken);
            }

            var destLookup = await _dbContext.Accounts
                .AsNoTracking()
                .Where(a => a.AccountNumber == destAccountNumber)
                .Select(a => new { a.Id })
                .FirstOrDefaultAsync(cancellationToken);

            if (destLookup is null)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                // Do NOT create FAILED Transactions row — DestinationAccountId FK does not exist.
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId,
                    processingToken,
                    statusCode: 404,
                    errorCode: "DESTINATION_NOT_FOUND",
                    detail: "Destination account was not found.",
                    sourceAccountId: null,
                    destAccountId: null,
                    amount: amount,
                    currency: currency,
                    description: description,
                    nowUtc: nowUtc,
                    cancellationToken: cancellationToken);
            }

            if (sourceLookup.Id == destLookup.Id)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                // Do NOT create FAILED Transactions row — violates SourceAccountId <> DestinationAccountId.
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId,
                    processingToken,
                    statusCode: 422,
                    errorCode: "SELF_TRANSFER_NOT_ALLOWED",
                    detail: "Source and destination accounts must be different.",
                    sourceAccountId: null,
                    destAccountId: null,
                    amount: amount,
                    currency: currency,
                    description: description,
                    nowUtc: nowUtc,
                    cancellationToken: cancellationToken);
            }

            // Step 5: Deterministic ascending Id lock order using SELECT ... FOR UPDATE.
            var minId = Math.Min(sourceLookup.Id, destLookup.Id);
            var maxId = Math.Max(sourceLookup.Id, destLookup.Id);

            var lockedAccounts = await _dbContext.Accounts
                .FromSqlInterpolated(
                    $"SELECT * FROM `Accounts` WHERE `Id` IN ({minId}, {maxId}) ORDER BY `Id` ASC FOR UPDATE")
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var source = lockedAccounts.FirstOrDefault(a => a.Id == sourceLookup.Id && a.CustomerId == customerId);
            var dest = lockedAccounts.FirstOrDefault(a => a.Id == destLookup.Id);

            if (source is null)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId,
                    processingToken,
                    404,
                    "SOURCE_ACCOUNT_NOT_FOUND",
                    "No source account was found for the authenticated customer.",
                    null,
                    null,
                    amount,
                    currency,
                    description,
                    nowUtc,
                    cancellationToken);
            }

            if (dest is null)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId,
                    processingToken,
                    404,
                    "DESTINATION_NOT_FOUND",
                    "Destination account was not found.",
                    null,
                    null,
                    amount,
                    currency,
                    description,
                    nowUtc,
                    cancellationToken);
            }

            // Step 6: Validate granular freeze rules and currency match.
            if (!source.CanSendTransfer())
            {
                var (code, message) = MapSourceStatusError(source.Status);
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId, processingToken, 422, code, message,
                    source.Id, dest.Id, amount, currency, description, nowUtc, cancellationToken);
            }

            if (!dest.CanReceiveTransfer())
            {
                var (code, message) = MapDestinationStatusError(dest.Status);
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId, processingToken, 422, code, message,
                    source.Id, dest.Id, amount, currency, description, nowUtc, cancellationToken);
            }

            if (!string.Equals(source.Currency, currency, StringComparison.Ordinal) ||
                !string.Equals(dest.Currency, currency, StringComparison.Ordinal))
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId, processingToken, 422,
                    "CURRENCY_MISMATCH",
                    "Source account, destination account, and transfer currency must match.",
                    source.Id, dest.Id, amount, currency, description, nowUtc, cancellationToken);
            }

            // Step 7: Lock IST (Asia/Kolkata) DailyTransferLimits row.
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT IGNORE INTO `DailyTransferLimits`
                   (`AccountId`, `TransferDateLocal`, `TotalTransferredAmount`, `TransferCount`, `UpdatedAtUtc`)
                   VALUES ({source.Id}, {istBusinessDate}, 0.00, 0, {nowUtc})",
                cancellationToken);

            var dailyLimit = await _dbContext.DailyTransferLimits
                .FromSqlInterpolated(
                    $@"SELECT * FROM `DailyTransferLimits`
                       WHERE `AccountId` = {source.Id} AND `TransferDateLocal` = {istBusinessDate}
                       FOR UPDATE")
                .AsNoTracking()
                .SingleAsync(cancellationToken);

            if (dailyLimit.TotalTransferredAmount + amount > source.DailyTransferLimitAmount)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId, processingToken, 422,
                    "DAILY_LIMIT_EXCEEDED",
                    "This transfer exceeds your daily transfer limit.",
                    source.Id, dest.Id, amount, currency, description, nowUtc, cancellationToken);
            }

            // Step 8: Validate sufficient balance inside lock.
            if (source.AvailableBalance < amount)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId, processingToken, 422,
                    "INSUFFICIENT_FUNDS",
                    "Insufficient available balance to complete this transfer.",
                    source.Id, dest.Id, amount, currency, description, nowUtc, cancellationToken);
            }

            // Step 9: Atomic conditional debit, credit, and daily limit increment.
            var debitRows = await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE `Accounts`
                   SET `AvailableBalance` = `AvailableBalance` - {amount},
                       `Version` = `Version` + 1,
                       `UpdatedAtUtc` = {nowUtc}
                   WHERE `Id` = {source.Id} AND `AvailableBalance` >= {amount}",
                cancellationToken);

            if (debitRows != 1)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    idempotencyRecordId, processingToken, 422,
                    "INSUFFICIENT_FUNDS",
                    "Insufficient available balance to complete this transfer.",
                    source.Id, dest.Id, amount, currency, description, nowUtc, cancellationToken);
            }

            var creditRows = await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE `Accounts`
                   SET `AvailableBalance` = `AvailableBalance` + {amount},
                       `Version` = `Version` + 1,
                       `UpdatedAtUtc` = {nowUtc}
                   WHERE `Id` = {dest.Id}",
                cancellationToken);

            if (creditRows != 1)
            {
                throw new InvalidOperationException("Failed to credit destination account inside transfer transaction.");
            }

            var limitRows = await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE `DailyTransferLimits`
                   SET `TotalTransferredAmount` = `TotalTransferredAmount` + {amount},
                       `TransferCount` = `TransferCount` + 1,
                       `UpdatedAtUtc` = {nowUtc}
                   WHERE `Id` = {dailyLimit.Id}",
                cancellationToken);

            if (limitRows != 1)
            {
                throw new InvalidOperationException("Failed to update daily transfer limit inside transfer transaction.");
            }

            // Step 10: Create 1 COMPLETED Transaction and exactly 2 balanced TransactionEntries.
            var referenceNumber = GenerateReferenceNumber(nowUtc);
            var completedTx = new Transaction
            {
                PublicId = Guid.NewGuid(),
                ReferenceNumber = referenceNumber,
                TransactionType = TransactionType.TRANSFER,
                SourceAccountId = source.Id,
                DestinationAccountId = dest.Id,
                Amount = amount,
                Currency = currency,
                Status = TransactionStatus.COMPLETED,
                Description = description,
                InitiatedAtUtc = nowUtc,
                CompletedAtUtc = nowUtc
            };

            _dbContext.Transactions.Add(completedTx);
            await _dbContext.SaveChangesAsync(cancellationToken);

            var sourceBalanceBefore = source.AvailableBalance;
            var sourceBalanceAfter = sourceBalanceBefore - amount;
            var destBalanceBefore = dest.AvailableBalance;
            var destBalanceAfter = destBalanceBefore + amount;

            var entries = new[]
            {
                new TransactionEntry
                {
                    TransactionId = completedTx.Id,
                    AccountId = source.Id,
                    EntryType = EntryType.DEBIT,
                    Amount = amount,
                    Currency = currency,
                    BalanceBefore = sourceBalanceBefore,
                    BalanceAfter = sourceBalanceAfter,
                    CreatedAtUtc = nowUtc
                },
                new TransactionEntry
                {
                    TransactionId = completedTx.Id,
                    AccountId = dest.Id,
                    EntryType = EntryType.CREDIT,
                    Amount = amount,
                    Currency = currency,
                    BalanceBefore = destBalanceBefore,
                    BalanceAfter = destBalanceAfter,
                    CreatedAtUtc = nowUtc
                }
            };

            LedgerInvariantChecker.EnsureBalancedTransfer(completedTx, entries);

            _dbContext.TransactionEntries.AddRange(entries);
            await _dbContext.SaveChangesAsync(cancellationToken);

            var responseDto = new TransferResponse(
                completedTx.PublicId,
                completedTx.ReferenceNumber,
                completedTx.Status.ToString(),
                source.PublicId,
                AccountNumberMasker.Mask(dest.AccountNumber),
                amount,
                currency,
                sourceBalanceAfter,
                description,
                completedTx.InitiatedAtUtc,
                completedTx.CompletedAtUtc!.Value);

            var responseJson = JsonSerializer.Serialize(responseDto, JsonOptions);

            // Step 11: Fenced idempotency completion inside TX2.
            var fencedRows = await IdempotencyLeaseHelper.TryCompleteFencedAsync(
                _dbContext,
                idempotencyRecordId,
                processingToken,
                completedTx.Id,
                statusCode: 201,
                responseJson,
                nowUtc,
                cancellationToken);

            if (fencedRows != 1)
            {
                // Lost claim ownership (stale worker) — roll back ALL financial & ledger mutations!
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await ReadWinnerOutcomeAsExecutionAsync(idempotencyRecordId, cancellationToken);
            }

            // Step 12: Commit TX2 atomically.
            await tx2.CommitAsync(cancellationToken);

            return new TransferExecutionResult(201, responseJson, IsIdempotentReplay: false);
        }
        catch
        {
            await tx2.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// TX3: Persists deterministic terminal failures (404 / 422) fenced by ProcessingToken.
    /// Creates a FAILED Transactions row (with 0 entries) ONLY when both source and destination
    /// account references exist and are distinct.
    /// </summary>
    private async Task<TransferExecutionResult> PersistFencedTerminalFailureAsync(
        ulong idempotencyRecordId,
        Guid processingToken,
        int statusCode,
        string errorCode,
        string detail,
        ulong? sourceAccountId,
        ulong? destAccountId,
        decimal amount,
        string currency,
        string? description,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var result = TransferService.BuildProblemResult(statusCode, errorCode, detail, isReplay: false);

        await using var tx3 = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            ulong? failedTxId = null;

            if (sourceAccountId.HasValue && destAccountId.HasValue && sourceAccountId.Value != destAccountId.Value)
            {
                var failedTx = new Transaction
                {
                    PublicId = Guid.NewGuid(),
                    ReferenceNumber = GenerateReferenceNumber(nowUtc),
                    TransactionType = TransactionType.TRANSFER,
                    SourceAccountId = sourceAccountId.Value,
                    DestinationAccountId = destAccountId.Value,
                    Amount = amount,
                    Currency = currency,
                    Status = TransactionStatus.FAILED,
                    Description = description,
                    FailureCode = errorCode,
                    FailureReason = detail.Length <= 255 ? detail : detail[..255],
                    InitiatedAtUtc = nowUtc,
                    CompletedAtUtc = nowUtc
                };

                _dbContext.Transactions.Add(failedTx);
                await _dbContext.SaveChangesAsync(cancellationToken);
                failedTxId = failedTx.Id;
            }

            var fencedRows = await IdempotencyLeaseHelper.TryFailFencedAsync(
                _dbContext,
                idempotencyRecordId,
                processingToken,
                failedTxId,
                statusCode,
                result.ResponseBodyJson,
                nowUtc,
                cancellationToken);

            if (fencedRows != 1)
            {
                await tx3.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await ReadWinnerOutcomeAsExecutionAsync(idempotencyRecordId, cancellationToken);
            }

            await tx3.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await tx3.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<TransferExecutionResult> ReadWinnerOutcomeAsExecutionAsync(
        ulong idempotencyRecordId,
        CancellationToken cancellationToken)
    {
        var winner = await IdempotencyLeaseHelper.ReadWinnerOutcomeAsync(
            _dbContext,
            idempotencyRecordId,
            cancellationToken);

        if (winner.IsTerminal)
        {
            return new TransferExecutionResult(
                winner.StatusCode!.Value,
                winner.ResponseBody!,
                IsIdempotentReplay: true);
        }

        return TransferService.BuildProblemResult(
            409,
            "IDEMPOTENCY_REQUEST_IN_PROGRESS",
            "A transfer with this Idempotency-Key is currently being processed. Please retry shortly.",
            isReplay: false,
            retryAfterSeconds: 2);
    }

    private static (string Code, string Message) MapSourceStatusError(AccountStatus status) => status switch
    {
        AccountStatus.DEBIT_FROZEN => ("ACCOUNT_DEBIT_FROZEN", "Outgoing transfers are blocked because the source account is debit-frozen."),
        AccountStatus.FULL_FROZEN => ("ACCOUNT_FULL_FROZEN", "Transfers are blocked because the source account is frozen."),
        AccountStatus.CLOSED => ("ACCOUNT_CLOSED", "Outgoing transfers are not allowed from a closed account."),
        _ => ("ACCOUNT_NOT_ACTIVE", "Source account is not active.")
    };

    private static (string Code, string Message) MapDestinationStatusError(AccountStatus status) => status switch
    {
        AccountStatus.FULL_FROZEN => ("DESTINATION_ACCOUNT_FULL_FROZEN", "Incoming transfers are blocked because the destination account is frozen."),
        AccountStatus.CLOSED => ("DESTINATION_ACCOUNT_CLOSED", "Incoming transfers are not allowed to a closed account."),
        _ => ("DESTINATION_ACCOUNT_NOT_ACTIVE", "Destination account is not active.")
    };

    private static string GenerateReferenceNumber(DateTime utcNow)
    {
        var suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
        return $"TXN-{utcNow:yyyyMMdd}-{suffix}";
    }
}
