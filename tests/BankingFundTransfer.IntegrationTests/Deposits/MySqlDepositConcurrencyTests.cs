using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Deposits;
using BankingFundTransfer.Application.DTOs.Transfers;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Infrastructure.Persistence;
using BankingFundTransfer.Infrastructure.Persistence.Repositories;
using BankingFundTransfer.Infrastructure.Time;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Deposits;

/// <summary>
/// Real MySQL 8.4 integration & concurrency tests for Admin-initiated deposits.
/// Runs ONLY when BANKING_TEST_MYSQL_CONNECTION is explicitly set against a migrated MySQL 8.4 database.
/// </summary>
public sealed class MySqlDepositConcurrencyTests
{
    private sealed class RequiresMySqlFactAttribute : FactAttribute
    {
        public RequiresMySqlFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BANKING_TEST_MYSQL_CONNECTION")))
            {
                Skip = "Set BANKING_TEST_MYSQL_CONNECTION to a migrated MySQL 8.4 database to run real MySQL deposit & concurrency tests.";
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

    private static SystemDateTimeProvider CreateClock() =>
        new(Options.Create(new TransferLimitOptions { BusinessTimeZoneId = "Asia/Kolkata" }));

    private sealed class TestAdminUser(Guid adminPublicId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? CustomerPublicId => adminPublicId;
        public string? Role => nameof(CustomerRole.ADMIN);
        public string? IpAddress => "127.0.0.1";
        public string? UserAgent => "MySqlDepositTests";
        public string? CorrelationId { get; } = $"corr-{Guid.NewGuid():N}";
    }

    private static ICurrentUser CreateAdminUser(Guid adminPublicId) => new TestAdminUser(adminPublicId);

    private static async Task<(Customer Customer, Account Account)> CreateUserAndAccountAsync(
        CustomerRole role = CustomerRole.CUSTOMER,
        decimal openingBalance = 0.00m,
        AccountStatus status = AccountStatus.ACTIVE,
        string currency = "INR")
    {
        await using var db = CreateDbContext();
        var now = DateTime.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var customer = new Customer
        {
            PublicId = Guid.NewGuid(),
            FullName = $"Test {suffix}",
            Email = $"dep.{suffix}@example.local",
            PhoneNumber = $"+917{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "HASH_NOT_USED",
            Role = role,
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
            AccountNumber = $"88{Random.Shared.Next(100000000, 999999999)}{Random.Shared.Next(10000, 99999)}",
            AccountType = AccountType.SAVINGS,
            Currency = currency,
            AvailableBalance = openingBalance,
            DailyTransferLimitAmount = 200000.00m,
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
    public async Task SuccessfulDeposit_ShouldCreateTxSingleCreditEntryAuditLogAndLeaveDailyLimitUntouched()
    {
        var (admin, _) = await CreateUserAndAccountAsync(CustomerRole.ADMIN);
        var (targetCustomer, target) = await CreateUserAndAccountAsync(CustomerRole.CUSTOMER, openingBalance: 250.00m);
        var extRef = $"UTR-{Guid.NewGuid():N}";
        var req = new InitiateDepositRequest(target.AccountNumber, 1500.00m, "INR", "BANK_TRANSFER", extRef, "Branch funding");
        var key = $"dep-ok-{Guid.NewGuid():N}";
        var hash = DepositRequestHasher.ComputeCanonicalHash(req);

        await using var db = CreateDbContext();
        var exec = new DepositExecutor(db, CreateClock(), CreateAdminUser(admin.PublicId));
        var claim = await exec.ClaimIdempotencyAsync(admin.Id, key, hash, DateTime.UtcNow);
        claim.Outcome.Should().Be(IdempotencyClaimOutcome.Claimed);

        var result = await exec.ExecuteFencedDepositAsync(admin.Id, admin.PublicId, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        result.StatusCode.Should().Be(201);

        await using var verify = CreateDbContext();
        var updatedAccount = await verify.Accounts.FindAsync(target.Id);
        updatedAccount!.AvailableBalance.Should().Be(1750.00m);
        updatedAccount.Version.Should().Be(2);

        var tx = await verify.Transactions.SingleAsync(t => t.DestinationAccountId == target.Id && t.TransactionType == TransactionType.DEPOSIT);
        tx.SourceAccountId.Should().BeNull();
        tx.Status.Should().Be(TransactionStatus.COMPLETED);
        tx.DepositChannel.Should().Be(DepositChannel.BANK_TRANSFER);
        tx.ExternalReference.Should().Be(extRef);
        tx.InitiatedByCustomerId.Should().Be(admin.Id);

        var entries = await verify.TransactionEntries.Where(e => e.TransactionId == tx.Id).ToListAsync();
        entries.Should().HaveCount(1);
        entries[0].EntryType.Should().Be(EntryType.CREDIT);
        entries[0].BalanceBefore.Should().Be(250.00m);
        entries[0].BalanceAfter.Should().Be(1750.00m);

        var audit = await verify.AuditLogs.SingleAsync(a => a.EventType == "DEPOSIT_COMPLETED" && a.EntityPublicId == tx.PublicId.ToString("D"));
        audit.ActorType.Should().Be(AuditActorType.ADMIN);
        audit.ActorCustomerId.Should().Be(admin.Id);
        audit.Outcome.Should().Be(AuditOutcome.SUCCESS);

        (await verify.DailyTransferLimits.AnyAsync(d => d.AccountId == target.Id)).Should().BeFalse();

        // Read repository projects deposit cleanly as CREDIT with reconciliation metadata
        var readRepo = new TransactionReadRepository(verify);
        var (items, total) = await readRepo.GetAccountTransactionsAsNoTrackingAsync(
            new TransactionHistoryFilter(target.Id, 1, 10, null, null, TransactionType.DEPOSIT, TransactionStatus.COMPLETED));
        total.Should().Be(1);
        items[0].Direction.Should().Be("CREDIT");
        items[0].DepositChannel.Should().Be(DepositChannel.BANK_TRANSFER);
        items[0].ExternalReference.Should().Be(extRef);
        items[0].BalanceBefore.Should().Be(250.00m);
        items[0].BalanceAfter.Should().Be(1750.00m);

        var detail = await readRepo.GetOwnedTransactionDetailsAsNoTrackingAsync(targetCustomer.PublicId, tx.PublicId);
        detail.Should().NotBeNull();
        detail!.Direction.Should().Be("CREDIT");
        detail.ExternalReference.Should().Be(extRef);
    }

    [RequiresMySqlFact]
    public async Task DepositToDebitFrozen_ShouldSucceed_AndFrozenClosedPendingShouldFail()
    {
        var (admin, _) = await CreateUserAndAccountAsync(CustomerRole.ADMIN);

        // DEBIT_FROZEN -> allowed
        var (_, debitFrozen) = await CreateUserAndAccountAsync(status: AccountStatus.DEBIT_FROZEN, openingBalance: 100.00m);
        await using (var db = CreateDbContext())
        {
            var exec = new DepositExecutor(db, CreateClock(), CreateAdminUser(admin.PublicId));
            var req = new InitiateDepositRequest(debitFrozen.AccountNumber, 50.00m, "INR", "CASH", $"DF-{Guid.NewGuid():N}");
            var claim = await exec.ClaimIdempotencyAsync(admin.Id, $"k-{Guid.NewGuid():N}", DepositRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            var res = await exec.ExecuteFencedDepositAsync(admin.Id, admin.PublicId, claim.IdempotencyRecordId, claim.ProcessingToken, req);
            res.StatusCode.Should().Be(201);
        }

        // FULL_FROZEN, CLOSED, PENDING_ACTIVATION -> 422
        foreach (var blockedStatus in new[] { AccountStatus.FULL_FROZEN, AccountStatus.CLOSED, AccountStatus.PENDING_ACTIVATION })
        {
            var (_, blocked) = await CreateUserAndAccountAsync(status: blockedStatus, openingBalance: 100.00m);
            await using var db = CreateDbContext();
            var exec = new DepositExecutor(db, CreateClock(), CreateAdminUser(admin.PublicId));
            var req = new InitiateDepositRequest(blocked.AccountNumber, 50.00m, "INR", "WIRE", $"BLK-{Guid.NewGuid():N}");
            var claim = await exec.ClaimIdempotencyAsync(admin.Id, $"k-{Guid.NewGuid():N}", DepositRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            var res = await exec.ExecuteFencedDepositAsync(admin.Id, admin.PublicId, claim.IdempotencyRecordId, claim.ProcessingToken, req);
            res.StatusCode.Should().Be(422, $"status {blockedStatus} must reject deposits");

            await using var verify = CreateDbContext();
            (await verify.Accounts.FindAsync(blocked.Id))!.AvailableBalance.Should().Be(100.00m);
            (await verify.Transactions.AnyAsync(t => t.DestinationAccountId == blocked.Id)).Should().BeFalse();
        }
    }

    [RequiresMySqlFact]
    public async Task FailedDepositFollowedByRetryWithSameExternalReference_ShouldSucceed()
    {
        var (admin, _) = await CreateUserAndAccountAsync(CustomerRole.ADMIN);
        var (_, account) = await CreateUserAndAccountAsync(status: AccountStatus.FULL_FROZEN, openingBalance: 100.00m);
        var extRef = $"RETRY-{Guid.NewGuid():N}";
        var req = new InitiateDepositRequest(account.AccountNumber, 200.00m, "INR", "CHEQUE", extRef);

        await using (var db = CreateDbContext())
        {
            var exec = new DepositExecutor(db, CreateClock(), CreateAdminUser(admin.PublicId));
            var claim1 = await exec.ClaimIdempotencyAsync(admin.Id, $"k1-{Guid.NewGuid():N}", DepositRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            var res1 = await exec.ExecuteFencedDepositAsync(admin.Id, admin.PublicId, claim1.IdempotencyRecordId, claim1.ProcessingToken, req);
            res1.StatusCode.Should().Be(422);
        }

        // Unfreeze account and retry with same ExternalReference + new Idempotency-Key
        await using (var db = CreateDbContext())
        {
            var acct = await db.Accounts.FindAsync(account.Id);
            acct!.Status = AccountStatus.ACTIVE;
            await db.SaveChangesAsync();
        }

        await using (var db = CreateDbContext())
        {
            var exec = new DepositExecutor(db, CreateClock(), CreateAdminUser(admin.PublicId));
            var claim2 = await exec.ClaimIdempotencyAsync(admin.Id, $"k2-{Guid.NewGuid():N}", DepositRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            var res2 = await exec.ExecuteFencedDepositAsync(admin.Id, admin.PublicId, claim2.IdempotencyRecordId, claim2.ProcessingToken, req);
            res2.StatusCode.Should().Be(201);
        }
    }

    [RequiresMySqlFact]
    public async Task ConcurrentDuplicateExternalReference_ShouldCreditOnceAndReturn409ForDuplicate()
    {
        var (admin, _) = await CreateUserAndAccountAsync(CustomerRole.ADMIN);
        var (_, account) = await CreateUserAndAccountAsync(openingBalance: 500.00m);
        var extRef = $"RACE-REF-{Guid.NewGuid():N}";
        var req = new InitiateDepositRequest(account.AccountNumber, 300.00m, "INR", "WIRE", extRef);
        var hash = DepositRequestHasher.ComputeCanonicalHash(req);

        var tasks = Enumerable.Range(0, 5).Select(async i =>
        {
            await using var db = CreateDbContext();
            var exec = new DepositExecutor(db, CreateClock(), CreateAdminUser(admin.PublicId));
            var claim = await exec.ClaimIdempotencyAsync(admin.Id, $"race-k-{i}-{Guid.NewGuid():N}", hash, DateTime.UtcNow);
            claim.Outcome.Should().Be(IdempotencyClaimOutcome.Claimed);
            return await exec.ExecuteFencedDepositAsync(admin.Id, admin.PublicId, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        results.Count(r => r.StatusCode == 201).Should().Be(1);
        results.Count(r => r.StatusCode == 409).Should().Be(4);

        await using var verify = CreateDbContext();
        (await verify.Accounts.FindAsync(account.Id))!.AvailableBalance.Should().Be(800.00m);
        (await verify.Transactions.CountAsync(t => t.DestinationAccountId == account.Id)).Should().Be(1);
    }

    [RequiresMySqlFact]
    public async Task IdempotencyKey_ShouldBeIsolatedBetweenTransferAndDepositForSameAdmin()
    {
        var (admin, adminAcct) = await CreateUserAndAccountAsync(CustomerRole.ADMIN, openingBalance: 1000.00m);
        var (_, destAcct) = await CreateUserAndAccountAsync(openingBalance: 100.00m);
        var sharedKey = $"shared-{Guid.NewGuid():N}";

        var transferReq = new InitiateTransferRequest(destAcct.AccountNumber, 100.00m, "INR", "Transfer");
        var depositReq = new InitiateDepositRequest(destAcct.AccountNumber, 250.00m, "INR", "CASH", $"ISO-{Guid.NewGuid():N}");

        await using (var db = CreateDbContext())
        {
            var txExec = new TransferExecutor(db, CreateClock());
            var claim = await txExec.ClaimIdempotencyAsync(admin.Id, sharedKey, TransferRequestHasher.ComputeCanonicalHash(transferReq), DateTime.UtcNow);
            claim.Outcome.Should().Be(IdempotencyClaimOutcome.Claimed);
            (await txExec.ExecuteFencedTransferAsync(admin.Id, claim.IdempotencyRecordId, claim.ProcessingToken, transferReq))
                .StatusCode.Should().Be(201);
        }

        await using (var db = CreateDbContext())
        {
            var depExec = new DepositExecutor(db, CreateClock(), CreateAdminUser(admin.PublicId));
            var claim = await depExec.ClaimIdempotencyAsync(admin.Id, sharedKey, DepositRequestHasher.ComputeCanonicalHash(depositReq), DateTime.UtcNow);
            claim.Outcome.Should().Be(IdempotencyClaimOutcome.Claimed);
            (await depExec.ExecuteFencedDepositAsync(admin.Id, admin.PublicId, claim.IdempotencyRecordId, claim.ProcessingToken, depositReq))
                .StatusCode.Should().Be(201);
        }

        await using var verify = CreateDbContext();
        (await verify.Accounts.FindAsync(adminAcct.Id))!.AvailableBalance.Should().Be(900.00m);
        (await verify.Accounts.FindAsync(destAcct.Id))!.AvailableBalance.Should().Be(450.00m);
    }

    [RequiresMySqlFact]
    public async Task ConcurrentDepositsAndTransfers_ShouldMaintainExactLedgerBalance()
    {
        var (admin, _) = await CreateUserAndAccountAsync(CustomerRole.ADMIN);
        var (_, account) = await CreateUserAndAccountAsync(openingBalance: 1000.00m);
        var (_, recipient) = await CreateUserAndAccountAsync(openingBalance: 0.00m);

        var depositTasks = Enumerable.Range(0, 4).Select(async i =>
        {
            await using var db = CreateDbContext();
            var exec = new DepositExecutor(db, CreateClock(), CreateAdminUser(admin.PublicId));
            var req = new InitiateDepositRequest(account.AccountNumber, 250.00m, "INR", "WIRE", $"MIX-D-{i}-{Guid.NewGuid():N}");
            var claim = await exec.ClaimIdempotencyAsync(admin.Id, $"mix-dk-{i}-{Guid.NewGuid():N}", DepositRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            return await exec.ExecuteFencedDepositAsync(admin.Id, admin.PublicId, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        });

        var transferTasks = Enumerable.Range(0, 4).Select(async i =>
        {
            await using var db = CreateDbContext();
            var sender = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == account.Id);
            var exec = new TransferExecutor(db, CreateClock());
            var req = new InitiateTransferRequest(recipient.AccountNumber, 100.00m, "INR", $"Mix {i}");
            var claim = await exec.ClaimIdempotencyAsync(sender.CustomerId, $"mix-tk-{i}-{Guid.NewGuid():N}", TransferRequestHasher.ComputeCanonicalHash(req), DateTime.UtcNow);
            return await exec.ExecuteFencedTransferAsync(sender.CustomerId, claim.IdempotencyRecordId, claim.ProcessingToken, req);
        });

        var depositArray = depositTasks.ToArray();
        var transferArray = transferTasks.ToArray();
        await Task.WhenAll(depositArray.Cast<Task>().Concat(transferArray));
        depositArray.Should().AllSatisfy(t => t.Result.StatusCode.Should().Be(201));
        transferArray.Should().AllSatisfy(t => t.Result.StatusCode.Should().Be(201));

        await using var verify = CreateDbContext();
        var acct = await verify.Accounts.FindAsync(account.Id);
        var entries = await verify.TransactionEntries.Where(e => e.AccountId == account.Id).ToListAsync();
        var expectedNet = 1000.00m
            + entries.Where(e => e.EntryType == EntryType.CREDIT).Sum(e => e.Amount)
            - entries.Where(e => e.EntryType == EntryType.DEBIT).Sum(e => e.Amount);
        acct!.AvailableBalance.Should().Be(expectedNet);
    }
}
