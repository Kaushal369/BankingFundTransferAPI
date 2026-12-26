using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Transfers;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Infrastructure.Persistence;
using BankingFundTransfer.Infrastructure.Time;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Transfers;

/// <summary>
/// Real MySQL 8.4 integration & concurrency tests.
/// Runs ONLY when BANKING_TEST_MYSQL_CONNECTION is explicitly set against a migrated MySQL 8.4 database.
/// Never auto-starts Docker or applies migrations automatically.
/// </summary>
public sealed class MySqlTransferConcurrencyTests
{
    private sealed class RequiresMySqlFactAttribute : FactAttribute
    {
        public RequiresMySqlFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BANKING_TEST_MYSQL_CONNECTION")))
            {
                Skip = "Set BANKING_TEST_MYSQL_CONNECTION to a migrated MySQL 8.4 database to run real locking & concurrency tests.";
            }
        }
    }

    private static BankingDbContext CreateDbContext()
    {
        var conn = Environment.GetEnvironmentVariable("BANKING_TEST_MYSQL_CONNECTION")!;
        var options = new DbContextOptionsBuilder<BankingDbContext>()
            .UseMySql(conn, new MySqlServerVersion(new Version(8, 4, 0)))
            .Options;
        return new BankingDbContext(options);
    }

    private static TransferExecutor CreateExecutor(BankingDbContext db)
    {
        var clock = new SystemDateTimeProvider(
            Options.Create(new TransferLimitOptions { BusinessTimeZoneId = "Asia/Kolkata" }));
        return new TransferExecutor(db, clock);
    }

    private static async Task<(Customer Customer, Account Account)> CreateAccountAsync(
        decimal openingBalance,
        AccountStatus status = AccountStatus.ACTIVE,
        string currency = "INR",
        decimal dailyLimit = 200000.00m)
    {
        await using var db = CreateDbContext();
        var now = DateTime.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var customer = new Customer
        {
            PublicId = Guid.NewGuid(),
            FullName = $"Test {suffix}",
            Email = $"test.{suffix}@example.local",
            PhoneNumber = $"+918{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "HASH_NOT_USED",
            Status = CustomerStatus.ACTIVE,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var account = new Account
        {
            PublicId = Guid.NewGuid(),
            CustomerId = customer.Id,
            AccountNumber = $"99{Random.Shared.Next(100000000, 999999999)}{Random.Shared.Next(10000, 99999)}",
            AccountType = AccountType.SAVINGS,
            Currency = currency,
            AvailableBalance = openingBalance,
            DailyTransferLimitAmount = dailyLimit,
            Status = status,
            Version = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return (customer, account);
    }

    [RequiresMySqlFact]
    public async Task SuccessfulTransfer_ShouldCreateOneCompletedTxAndTwoBalancedEntries()
    {
        var (srcCustomer, src) = await CreateAccountAsync(1000.00m);
        var (_, dst) = await CreateAccountAsync(250.00m);
        var req = new InitiateTransferRequest(dst.AccountNumber, 300.00m, "INR", "Invoice");
        var key = $"mysql-ok-{Guid.NewGuid():N}";
        var hash = TransferRequestHasher.ComputeCanonicalHash(req);

        await using var db = CreateDbContext();
        var exec = CreateExecutor(db);
        var claim = await exec.ClaimIdempotencyAsync(srcCustomer.Id, key, hash, DateTime.UtcNow);
        claim.Outcome.Should().Be(IdempotencyClaimOutcome.Claimed);

        var result = await exec.ExecuteFencedTransferAsync(srcCustomer.Id, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        result.StatusCode.Should().Be(201);

        await using var verify = CreateDbContext();
        (await verify.Accounts.FindAsync(src.Id))!.AvailableBalance.Should().Be(700.00m);
        (await verify.Accounts.FindAsync(dst.Id))!.AvailableBalance.Should().Be(550.00m);

        var tx = await verify.Transactions.SingleAsync(t => t.SourceAccountId == src.Id && t.DestinationAccountId == dst.Id);
        tx.Status.Should().Be(TransactionStatus.COMPLETED);
        var entries = await verify.TransactionEntries.Where(e => e.TransactionId == tx.Id).ToListAsync();
        entries.Should().HaveCount(2);
        entries.Single(e => e.EntryType == EntryType.DEBIT).BalanceAfter.Should().Be(700.00m);
        entries.Single(e => e.EntryType == EntryType.CREDIT).BalanceAfter.Should().Be(550.00m);
    }

    [RequiresMySqlFact]
    public async Task InvalidDestinationAndSelfTransfer_ShouldNotCreateTransactionsRows()
    {
        var (srcCustomer, src) = await CreateAccountAsync(1000.00m);

        // Missing destination -> 404, 0 Transactions rows
        var missingReq = new InitiateTransferRequest("0000000000000000", 50m, "INR");
        var missingKey = $"mysql-404-{Guid.NewGuid():N}";
        await using (var db = CreateDbContext())
        {
            var exec = CreateExecutor(db);
            var claim = await exec.ClaimIdempotencyAsync(srcCustomer.Id, missingKey, TransferRequestHasher.ComputeCanonicalHash(missingReq), DateTime.UtcNow);
            var res = await exec.ExecuteFencedTransferAsync(srcCustomer.Id, claim.IdempotencyRecordId, claim.ProcessingToken, missingReq);
            res.StatusCode.Should().Be(404);
        }

        // Self-transfer -> 422, 0 Transactions rows
        var selfReq = new InitiateTransferRequest(src.AccountNumber, 50m, "INR");
        var selfKey = $"mysql-self-{Guid.NewGuid():N}";
        await using (var db = CreateDbContext())
        {
            var exec = CreateExecutor(db);
            var claim = await exec.ClaimIdempotencyAsync(srcCustomer.Id, selfKey, TransferRequestHasher.ComputeCanonicalHash(selfReq), DateTime.UtcNow);
            var res = await exec.ExecuteFencedTransferAsync(srcCustomer.Id, claim.IdempotencyRecordId, claim.ProcessingToken, selfReq);
            res.StatusCode.Should().Be(422);
        }

        await using var verify = CreateDbContext();
        (await verify.Transactions.CountAsync(t => t.SourceAccountId == src.Id || t.DestinationAccountId == src.Id)).Should().Be(0);
    }

    [RequiresMySqlFact]
    public async Task ConcurrentDoubleSpend_ShouldAllowExactlyOneTransferAndNeverGoNegative()
    {
        var (srcCustomer, src) = await CreateAccountAsync(100.00m);
        var (_, dst) = await CreateAccountAsync(0.00m);

        var tasks = Enumerable.Range(0, 10).Select(async i =>
        {
            var req = new InitiateTransferRequest(dst.AccountNumber, 60.00m, "INR", $"race-{i}");
            await using var db = CreateDbContext();
            var exec = CreateExecutor(db);
            var claim = await exec.ClaimIdempotencyAsync(srcCustomer.Id, $"ds-{Guid.NewGuid():N}", TransferRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            return await exec.ExecuteFencedTransferAsync(srcCustomer.Id, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        });

        var results = await Task.WhenAll(tasks);
        results.Count(r => r.StatusCode == 201).Should().Be(1);
        results.Count(r => r.StatusCode == 422).Should().Be(9);

        await using var verify = CreateDbContext();
        (await verify.Accounts.FindAsync(src.Id))!.AvailableBalance.Should().Be(40.00m);
        (await verify.Accounts.FindAsync(dst.Id))!.AvailableBalance.Should().Be(60.00m);
    }

    [RequiresMySqlFact]
    public async Task ConcurrentOppositeDirections_ShouldConserveTotalBalance()
    {
        var (custA, accA) = await CreateAccountAsync(5000.00m);
        var (custB, accB) = await CreateAccountAsync(5000.00m);

        var aToB = Enumerable.Range(0, 5).Select(async i =>
        {
            var req = new InitiateTransferRequest(accB.AccountNumber, 100.00m, "INR", $"ab-{i}");
            await using var db = CreateDbContext();
            var exec = CreateExecutor(db);
            var claim = await exec.ClaimIdempotencyAsync(custA.Id, $"ab-{Guid.NewGuid():N}", TransferRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            return await exec.ExecuteFencedTransferAsync(custA.Id, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        });

        var bToA = Enumerable.Range(0, 5).Select(async i =>
        {
            var req = new InitiateTransferRequest(accA.AccountNumber, 100.00m, "INR", $"ba-{i}");
            await using var db = CreateDbContext();
            var exec = CreateExecutor(db);
            var claim = await exec.ClaimIdempotencyAsync(custB.Id, $"ba-{Guid.NewGuid():N}", TransferRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            return await exec.ExecuteFencedTransferAsync(custB.Id, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        });

        var results = await Task.WhenAll(aToB.Concat(bToA));
        results.Should().OnlyContain(r => r.StatusCode == 201 || r.StatusCode == 503);

        await using var verify = CreateDbContext();
        var balA = (await verify.Accounts.FindAsync(accA.Id))!.AvailableBalance;
        var balB = (await verify.Accounts.FindAsync(accB.Id))!.AvailableBalance;
        (balA + balB).Should().Be(10000.00m);
    }

    [RequiresMySqlFact]
    public async Task StaleProcessingToken_ShouldRollbackTx2WithoutMutatingBalances()
    {
        var (srcCustomer, src) = await CreateAccountAsync(1000.00m);
        var (_, dst) = await CreateAccountAsync(0.00m);
        var req = new InitiateTransferRequest(dst.AccountNumber, 200.00m, "INR");
        var key = $"mysql-fence-{Guid.NewGuid():N}";

        await using var db = CreateDbContext();
        var exec = CreateExecutor(db);
        var claim = await exec.ClaimIdempotencyAsync(srcCustomer.Id, key, TransferRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);

        // Simulate lease takeover replacing ProcessingToken in DB
        await using (var otherDb = CreateDbContext())
        {
            var row = await otherDb.IdempotencyRequests.FindAsync(claim.IdempotencyRecordId);
            row!.ProcessingToken = Guid.NewGuid();
            await otherDb.SaveChangesAsync();
        }

        // Stale worker attempts TX2 with superseded token -> MUST roll back!
        var staleResult = await exec.ExecuteFencedTransferAsync(srcCustomer.Id, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        staleResult.StatusCode.Should().Be(409);

        await using var verify = CreateDbContext();
        (await verify.Accounts.FindAsync(src.Id))!.AvailableBalance.Should().Be(1000.00m);
        (await verify.Accounts.FindAsync(dst.Id))!.AvailableBalance.Should().Be(0.00m);
        (await verify.TransactionEntries.CountAsync(e => e.AccountId == src.Id || e.AccountId == dst.Id)).Should().Be(0);
    }

    [RequiresMySqlFact]
    public async Task ConcurrentIdenticalIdempotencyKey_ShouldExecuteTransferOnlyOnce()
    {
        var (srcCustomer, src) = await CreateAccountAsync(1000.00m);
        var (_, dst) = await CreateAccountAsync(0.00m);
        var req = new InitiateTransferRequest(dst.AccountNumber, 250.00m, "INR", "dup-race");
        var sharedKey = $"same-key-{Guid.NewGuid():N}";
        var hash = TransferRequestHasher.ComputeCanonicalHash(req);

        var tasks = Enumerable.Range(0, 5).Select(async _ =>
        {
            await using var db = CreateDbContext();
            var exec = CreateExecutor(db);
            var claim = await exec.ClaimIdempotencyAsync(srcCustomer.Id, sharedKey, hash, DateTime.UtcNow);
            return claim.Outcome switch
            {
                IdempotencyClaimOutcome.Claimed => await exec.ExecuteFencedTransferAsync(srcCustomer.Id, claim.IdempotencyRecordId, claim.ProcessingToken, req),
                IdempotencyClaimOutcome.Replay => new TransferExecutionResult(claim.CachedStatusCode!.Value, claim.CachedResponseBody!, true),
                _ => new TransferExecutionResult(409, "{}", false)
            };
        });

        var results = await Task.WhenAll(tasks);
        results.Count(r => r.StatusCode == 201 && !r.IsIdempotentReplay).Should().Be(1);
        results.Should().OnlyContain(r => r.StatusCode == 201 || r.StatusCode == 409);

        await using var verify = CreateDbContext();
        (await verify.Accounts.FindAsync(src.Id))!.AvailableBalance.Should().Be(750.00m);
        (await verify.Accounts.FindAsync(dst.Id))!.AvailableBalance.Should().Be(250.00m);
        (await verify.Transactions.CountAsync(t => t.SourceAccountId == src.Id && t.DestinationAccountId == dst.Id)).Should().Be(1);
    }

    [RequiresMySqlFact]
    public async Task FreezeCurrencyAndDailyLimitFailures_ShouldCreateFailedTxWithZeroEntries()
    {
        var (frozenCust, frozenSrc) = await CreateAccountAsync(5000.00m, status: AccountStatus.DEBIT_FROZEN);
        var (activeCust, activeSrc) = await CreateAccountAsync(5000.00m, dailyLimit: 100.00m);
        var (_, frozenDst) = await CreateAccountAsync(0.00m, status: AccountStatus.FULL_FROZEN);
        var (_, debitFrozenDst) = await CreateAccountAsync(0.00m, status: AccountStatus.DEBIT_FROZEN);
        var (_, usdDst) = await CreateAccountAsync(0.00m, currency: "USD");

        // DEBIT_FROZEN source -> 422
        await RunTransferAsync(frozenCust.Id, new InitiateTransferRequest(debitFrozenDst.AccountNumber, 50m, "INR"), 422);
        // ACTIVE -> DEBIT_FROZEN destination -> 201 (incoming allowed!)
        await RunTransferAsync(activeCust.Id, new InitiateTransferRequest(debitFrozenDst.AccountNumber, 50m, "INR"), 201);
        // ACTIVE -> FULL_FROZEN destination -> 422
        await RunTransferAsync(activeCust.Id, new InitiateTransferRequest(frozenDst.AccountNumber, 10m, "INR"), 422);
        // Currency mismatch -> 422
        await RunTransferAsync(activeCust.Id, new InitiateTransferRequest(usdDst.AccountNumber, 10m, "INR"), 422);
        // Daily limit exceeded (50 used + 60 > 100) -> 422
        await RunTransferAsync(activeCust.Id, new InitiateTransferRequest(debitFrozenDst.AccountNumber, 60m, "INR"), 422);

        await using var verify = CreateDbContext();
        var failedIds = await verify.Transactions
            .Where(t => t.Status == TransactionStatus.FAILED && (t.SourceAccountId == frozenSrc.Id || t.SourceAccountId == activeSrc.Id))
            .Select(t => t.Id)
            .ToListAsync();
        failedIds.Should().HaveCount(4);
        (await verify.TransactionEntries.CountAsync(e => failedIds.Contains(e.TransactionId))).Should().Be(0);
    }

    private static async Task RunTransferAsync(ulong customerId, InitiateTransferRequest req, int expectedStatus)
    {
        await using var db = CreateDbContext();
        var exec = CreateExecutor(db);
        var claim = await exec.ClaimIdempotencyAsync(customerId, $"chk-{Guid.NewGuid():N}", TransferRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
        var res = await exec.ExecuteFencedTransferAsync(customerId, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        res.StatusCode.Should().Be(expectedStatus);
    }
}
