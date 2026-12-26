using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Deposits;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Domain.Helpers;
using Microsoft.EntityFrameworkCore;

namespace BankingFundTransfer.Infrastructure.Persistence;

public sealed class DepositExecutor : IDepositExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly BankingDbContext _dbContext;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ICurrentUser _currentUser;

    public DepositExecutor(
        BankingDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        ICurrentUser currentUser)
    {
        _dbContext = dbContext;
        _dateTimeProvider = dateTimeProvider;
        _currentUser = currentUser;
    }

    public Task<IdempotencyClaimResult> ClaimIdempotencyAsync(
        ulong adminCustomerId,
        string idempotencyKey,
        string requestHash,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
        => IdempotencyLeaseHelper.ClaimAsync(
            _dbContext,
            adminCustomerId,
            IdempotencyLeaseHelper.DepositOperation,
            idempotencyKey,
            requestHash,
            nowUtc,
            cancellationToken);

    public async Task<DepositExecutionResult> ExecuteFencedDepositAsync(
        ulong adminCustomerId,
        Guid adminPublicId,
        ulong idempotencyRecordId,
        Guid processingToken,
        InitiateDepositRequest request,
        CancellationToken cancellationToken = default)
    {
        var destAccountNumber = request.DestinationAccountNumber.Trim();
        var currency = request.Currency.Trim().ToUpperInvariant();
        var channel = Enum.Parse<DepositChannel>(request.DepositChannel.Trim(), ignoreCase: true);
        var externalReference = request.ExternalReference.Trim();
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        var amount = request.Amount;

        try
        {
            return await TransientDbRetryHelper.ExecuteWithRetryAsync(
                (_, ct) => ExecuteTx2AttemptAsync(
                    adminCustomerId,
                    adminPublicId,
                    idempotencyRecordId,
                    processingToken,
                    destAccountNumber,
                    amount,
                    currency,
                    channel,
                    externalReference,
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
            await IdempotencyLeaseHelper.TryReleaseLeaseAsync(
                _dbContext,
                _dateTimeProvider,
                idempotencyRecordId,
                processingToken,
                cancellationToken);

            return DepositService.BuildProblemResult(
                503,
                "DEPOSIT_TEMPORARILY_UNAVAILABLE",
                "The deposit could not be completed due to temporary database contention. Please retry with the same Idempotency-Key.",
                isReplay: false);
        }
    }

    private async Task<DepositExecutionResult> ExecuteTx2AttemptAsync(
        ulong adminCustomerId,
        Guid adminPublicId,
        ulong idempotencyRecordId,
        Guid processingToken,
        string destAccountNumber,
        decimal amount,
        string currency,
        DepositChannel channel,
        string externalReference,
        string? description,
        CancellationToken cancellationToken)
    {
        _dbContext.ChangeTracker.Clear();
        var nowUtc = _dateTimeProvider.UtcNow;

        await using var tx2 = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            // Step 1: Resolve destination account Id.
            var destLookup = await _dbContext.Accounts
                .AsNoTracking()
                .Where(a => a.AccountNumber == destAccountNumber)
                .Select(a => new { a.Id, a.PublicId })
                .FirstOrDefaultAsync(cancellationToken);

            if (destLookup is null)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    adminCustomerId, idempotencyRecordId, processingToken,
                    statusCode: 404,
                    errorCode: "DESTINATION_NOT_FOUND",
                    detail: "Destination account was not found.",
                    destAccountPublicId: null,
                    destAccountNumber, amount, currency, channel, externalReference,
                    nowUtc, cancellationToken);
            }

            // Step 2: Early duplicate (DepositChannel, ExternalReference) check before locking.
            var externalRefExists = await _dbContext.Transactions
                .AsNoTracking()
                .AnyAsync(
                    t => t.TransactionType == TransactionType.DEPOSIT &&
                         t.DepositChannel == channel &&
                         t.ExternalReference == externalReference,
                    cancellationToken);

            if (externalRefExists)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    adminCustomerId, idempotencyRecordId, processingToken,
                    statusCode: 409,
                    errorCode: "DUPLICATE_EXTERNAL_REFERENCE",
                    detail: "A deposit with this channel and external reference has already been completed.",
                    destAccountPublicId: destLookup.PublicId,
                    destAccountNumber, amount, currency, channel, externalReference,
                    nowUtc, cancellationToken);
            }

            // Step 3: Lock destination account row for exact BalanceBefore / BalanceAfter integrity.
            var dest = await _dbContext.Accounts
                .FromSqlInterpolated(
                    $"SELECT * FROM `Accounts` WHERE `Id` = {destLookup.Id} FOR UPDATE")
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);

            if (dest is null)
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    adminCustomerId, idempotencyRecordId, processingToken,
                    statusCode: 404,
                    errorCode: "DESTINATION_NOT_FOUND",
                    detail: "Destination account was not found.",
                    destAccountPublicId: null,
                    destAccountNumber, amount, currency, channel, externalReference,
                    nowUtc, cancellationToken);
            }

            // Step 4: Validate account status (ACTIVE and DEBIT_FROZEN allowed) and currency match.
            if (!dest.CanReceiveDeposit())
            {
                var (code, message) = MapDestinationStatusError(dest.Status);
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    adminCustomerId, idempotencyRecordId, processingToken,
                    statusCode: 422,
                    errorCode: code,
                    detail: message,
                    destAccountPublicId: dest.PublicId,
                    destAccountNumber, amount, currency, channel, externalReference,
                    nowUtc, cancellationToken);
            }

            if (!string.Equals(dest.Currency, currency, StringComparison.Ordinal))
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await PersistFencedTerminalFailureAsync(
                    adminCustomerId, idempotencyRecordId, processingToken,
                    statusCode: 422,
                    errorCode: "CURRENCY_MISMATCH",
                    detail: "Destination account currency and deposit currency must match.",
                    destAccountPublicId: dest.PublicId,
                    destAccountNumber, amount, currency, channel, externalReference,
                    nowUtc, cancellationToken);
            }

            // Step 5: Atomic balance increment (deposits do NOT consume DailyTransferLimits).
            var creditRows = await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE `Accounts`
                   SET `AvailableBalance` = `AvailableBalance` + {amount},
                       `Version` = `Version` + 1,
                       `UpdatedAtUtc` = {nowUtc}
                   WHERE `Id` = {dest.Id}",
                cancellationToken);

            if (creditRows != 1)
            {
                throw new InvalidOperationException("Failed to credit destination account inside deposit transaction.");
            }

            // Step 6: Insert 1 COMPLETED DEPOSIT Transaction (single-sided; SourceAccountId = NULL).
            var referenceNumber = GenerateReferenceNumber(nowUtc);
            var completedTx = new Transaction
            {
                PublicId = Guid.NewGuid(),
                ReferenceNumber = referenceNumber,
                TransactionType = TransactionType.DEPOSIT,
                SourceAccountId = null,
                DestinationAccountId = dest.Id,
                Amount = amount,
                Currency = currency,
                Status = TransactionStatus.COMPLETED,
                DepositChannel = channel,
                ExternalReference = externalReference,
                InitiatedByCustomerId = adminCustomerId,
                Description = description,
                InitiatedAtUtc = nowUtc,
                CompletedAtUtc = nowUtc
            };

            _dbContext.Transactions.Add(completedTx);
            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex) when (TransientDbRetryHelper.IsDuplicateKeyError(ex))
            {
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();

                // Verify whether the 1062 came from a concurrent duplicate (DepositChannel, ExternalReference).
                var raceDuplicate = await _dbContext.Transactions
                    .AsNoTracking()
                    .AnyAsync(
                        t => t.TransactionType == TransactionType.DEPOSIT &&
                             t.DepositChannel == channel &&
                             t.ExternalReference == externalReference,
                        cancellationToken);

                if (raceDuplicate)
                {
                    return await PersistFencedTerminalFailureAsync(
                        adminCustomerId, idempotencyRecordId, processingToken,
                        statusCode: 409,
                        errorCode: "DUPLICATE_EXTERNAL_REFERENCE",
                        detail: "A deposit with this channel and external reference has already been completed.",
                        destAccountPublicId: dest.PublicId,
                        destAccountNumber, amount, currency, channel, externalReference,
                        nowUtc, cancellationToken);
                }

                throw;
            }

            // Step 7: Insert exactly 1 CREDIT TransactionEntry and verify deposit ledger invariants.
            var balanceBefore = dest.AvailableBalance;
            var balanceAfter = balanceBefore + amount;
            var entry = new TransactionEntry
            {
                TransactionId = completedTx.Id,
                AccountId = dest.Id,
                EntryType = EntryType.CREDIT,
                Amount = amount,
                Currency = currency,
                BalanceBefore = balanceBefore,
                BalanceAfter = balanceAfter,
                CreatedAtUtc = nowUtc
            };

            LedgerInvariantChecker.EnsureValidDeposit(completedTx, new[] { entry });

            _dbContext.TransactionEntries.Add(entry);

            var maskedAccountNumber = AccountNumberMasker.Mask(dest.AccountNumber);
            _dbContext.AuditLogs.Add(CreateAuditLog(
                eventType: "DEPOSIT_COMPLETED",
                entityType: "Transaction",
                entityPublicId: completedTx.PublicId.ToString("D"),
                adminCustomerId: adminCustomerId,
                outcome: AuditOutcome.SUCCESS,
                metadata: new
                {
                    accountPublicId = dest.PublicId.ToString("D"),
                    maskedAccountNumber,
                    amount,
                    currency,
                    depositChannel = channel.ToString(),
                    externalReference,
                    referenceNumber,
                    balanceBefore,
                    balanceAfter
                },
                nowUtc: nowUtc));

            await _dbContext.SaveChangesAsync(cancellationToken);

            var responseDto = new DepositResponse(
                completedTx.PublicId,
                completedTx.ReferenceNumber,
                completedTx.TransactionType.ToString(),
                completedTx.Status.ToString(),
                dest.PublicId,
                maskedAccountNumber,
                amount,
                currency,
                balanceBefore,
                balanceAfter,
                channel.ToString(),
                externalReference,
                description,
                adminPublicId,
                completedTx.InitiatedAtUtc,
                completedTx.CompletedAtUtc!.Value);

            var responseJson = JsonSerializer.Serialize(responseDto, JsonOptions);

            // Step 8: Fenced idempotency completion inside TX2.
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
                // Lost claim ownership (stale worker) — roll back ALL balance, ledger, and audit mutations!
                await tx2.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                return await ReadWinnerOutcomeAsExecutionAsync(idempotencyRecordId, cancellationToken);
            }

            await tx2.CommitAsync(cancellationToken);

            return new DepositExecutionResult(201, responseJson, IsIdempotentReplay: false);
        }
        catch
        {
            await tx2.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// TX3: Persists deterministic terminal failures (404 / 409 / 422) fenced by ProcessingToken
    /// and writes a FAILURE AuditLog. Does NOT insert FAILED rows into Transactions so that a
    /// legitimate retry with the same ExternalReference and a new Idempotency-Key succeeds.
    /// </summary>
    private async Task<DepositExecutionResult> PersistFencedTerminalFailureAsync(
        ulong adminCustomerId,
        ulong idempotencyRecordId,
        Guid processingToken,
        int statusCode,
        string errorCode,
        string detail,
        Guid? destAccountPublicId,
        string destAccountNumber,
        decimal amount,
        string currency,
        DepositChannel channel,
        string externalReference,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var result = DepositService.BuildProblemResult(statusCode, errorCode, detail, isReplay: false);

        await using var tx3 = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var fencedRows = await IdempotencyLeaseHelper.TryFailFencedAsync(
                _dbContext,
                idempotencyRecordId,
                processingToken,
                failedTransactionId: null,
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

            _dbContext.AuditLogs.Add(CreateAuditLog(
                eventType: "DEPOSIT_FAILED",
                entityType: "Account",
                entityPublicId: destAccountPublicId?.ToString("D"),
                adminCustomerId: adminCustomerId,
                outcome: AuditOutcome.FAILURE,
                metadata: new
                {
                    errorCode,
                    maskedAccountNumber = AccountNumberMasker.Mask(destAccountNumber),
                    amount,
                    currency,
                    depositChannel = channel.ToString(),
                    externalReference
                },
                nowUtc: nowUtc));

            await _dbContext.SaveChangesAsync(cancellationToken);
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

    private async Task<DepositExecutionResult> ReadWinnerOutcomeAsExecutionAsync(
        ulong idempotencyRecordId,
        CancellationToken cancellationToken)
    {
        var winner = await IdempotencyLeaseHelper.ReadWinnerOutcomeAsync(
            _dbContext,
            idempotencyRecordId,
            cancellationToken);

        if (winner.IsTerminal)
        {
            return new DepositExecutionResult(
                winner.StatusCode!.Value,
                winner.ResponseBody!,
                IsIdempotentReplay: true);
        }

        return DepositService.BuildProblemResult(
            409,
            "IDEMPOTENCY_REQUEST_IN_PROGRESS",
            "A deposit with this Idempotency-Key is currently being processed. Please retry shortly.",
            isReplay: false,
            retryAfterSeconds: 2);
    }

    private AuditLog CreateAuditLog(
        string eventType,
        string entityType,
        string? entityPublicId,
        ulong adminCustomerId,
        AuditOutcome outcome,
        object metadata,
        DateTime nowUtc)
    {
        return new AuditLog
        {
            PublicId = Guid.NewGuid(),
            EventType = eventType,
            EntityType = entityType,
            EntityPublicId = entityPublicId,
            ActorCustomerId = adminCustomerId,
            ActorType = AuditActorType.ADMIN,
            Outcome = outcome,
            IpAddress = Truncate(_currentUser.IpAddress, 64),
            UserAgent = Truncate(_currentUser.UserAgent, 256),
            CorrelationId = Truncate(_currentUser.CorrelationId, 64),
            Metadata = JsonSerializer.Serialize(metadata),
            CreatedAtUtc = nowUtc
        };
    }

    private static (string Code, string Message) MapDestinationStatusError(AccountStatus status) => status switch
    {
        AccountStatus.FULL_FROZEN => ("DESTINATION_ACCOUNT_FULL_FROZEN", "Deposits are blocked because the destination account is frozen."),
        AccountStatus.CLOSED => ("DESTINATION_ACCOUNT_CLOSED", "Deposits are not allowed to a closed account."),
        _ => ("DESTINATION_ACCOUNT_NOT_ACTIVE", "Destination account is not active.")
    };

    private static string GenerateReferenceNumber(DateTime utcNow)
    {
        var suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
        return $"DEP-{utcNow:yyyyMMdd}-{suffix}";
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
