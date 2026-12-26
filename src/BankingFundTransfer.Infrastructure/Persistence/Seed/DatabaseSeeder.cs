using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BankingFundTransfer.Infrastructure.Persistence.Seed;

/// <summary>
/// Development-only, idempotent database seeder.
/// Uses the approved single-sided OPENING_BALANCE exception (1 CREDIT entry, SourceAccountId = NULL)
/// for non-zero dev seed balances — NOT double-entry transfer postings.
/// Must never run in Staging or Production.
/// </summary>
public class DatabaseSeeder
{
    // Intentionally non-loginable placeholder until Phase 3 implements PasswordHasher<Customer>.
    private const string SeedPasswordHashPlaceholder = "DEV_SEED_PASSWORD_NOT_SET";

    private readonly BankingDbContext _dbContext;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly CurrencyOptions _currencyOptions;
    private readonly TransferLimitOptions _limitOptions;
    private readonly ILogger<DatabaseSeeder> _logger;

    public DatabaseSeeder(
        BankingDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        IOptions<CurrencyOptions> currencyOptions,
        IOptions<TransferLimitOptions> limitOptions,
        ILogger<DatabaseSeeder> logger)
    {
        _dbContext = dbContext;
        _dateTimeProvider = dateTimeProvider;
        _currencyOptions = currencyOptions.Value;
        _limitOptions = limitOptions.Value;
        _logger = logger;
    }

    public async Task SeedDevelopmentDataAsync(bool isDevelopment, CancellationToken cancellationToken = default)
    {
        if (!isDevelopment)
        {
            _logger.LogInformation("Skipping database seeding because environment is not Development.");
            return;
        }

        var nowUtc = _dateTimeProvider.UtcNow;
        var currency = _currencyOptions.DefaultCurrency;
        var defaultDailyLimit = _limitOptions.DefaultDailyTransferLimitAmount;

        var seedItems = new[]
        {
            new SeedCustomerSpec(
                CustomerPublicId: Guid.Parse("11111111-1111-4111-8111-000000000001"),
                FullName: "Aarav Sharma",
                Email: "aarav.sharma@example.local",
                PhoneNumber: "+919800000001",
                AccountPublicId: Guid.Parse("22222222-2222-4222-8222-000000000001"),
                AccountNumber: "1000000000001001",
                Status: AccountStatus.ACTIVE,
                OpeningBalance: 50000.00m,
                OpeningReference: "OPEN-SEED-2026-1001"),
            new SeedCustomerSpec(
                CustomerPublicId: Guid.Parse("11111111-1111-4111-8111-000000000002"),
                FullName: "Priya Nair",
                Email: "priya.nair@example.local",
                PhoneNumber: "+919800000002",
                AccountPublicId: Guid.Parse("22222222-2222-4222-8222-000000000002"),
                AccountNumber: "1000000000001002",
                Status: AccountStatus.ACTIVE,
                OpeningBalance: 25000.00m,
                OpeningReference: "OPEN-SEED-2026-1002"),
            new SeedCustomerSpec(
                CustomerPublicId: Guid.Parse("11111111-1111-4111-8111-000000000003"),
                FullName: "Rohan Kulkarni",
                Email: "rohan.kulkarni@example.local",
                PhoneNumber: "+919800000003",
                AccountPublicId: Guid.Parse("22222222-2222-4222-8222-000000000003"),
                AccountNumber: "1000000000001003",
                Status: AccountStatus.DEBIT_FROZEN,
                OpeningBalance: 10000.00m,
                OpeningReference: "OPEN-SEED-2026-1003")
        };

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        foreach (var spec in seedItems)
        {
            var customer = await _dbContext.Customers
                .FirstOrDefaultAsync(c => c.Email == spec.Email, cancellationToken);

            if (customer is null)
            {
                customer = new Customer
                {
                    PublicId = spec.CustomerPublicId,
                    FullName = spec.FullName,
                    Email = spec.Email,
                    PhoneNumber = spec.PhoneNumber,
                    PasswordHash = SeedPasswordHashPlaceholder,
                    Status = CustomerStatus.ACTIVE,
                    CreatedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc
                };

                _dbContext.Customers.Add(customer);
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            var account = await _dbContext.Accounts
                .FirstOrDefaultAsync(a => a.AccountNumber == spec.AccountNumber, cancellationToken);

            if (account is null)
            {
                // Start at 0.00; non-zero opening balance is applied strictly via OPENING_BALANCE entry below.
                account = new Account
                {
                    PublicId = spec.AccountPublicId,
                    CustomerId = customer.Id,
                    AccountNumber = spec.AccountNumber,
                    AccountType = AccountType.SAVINGS,
                    Currency = currency,
                    AvailableBalance = 0.00m,
                    DailyTransferLimitAmount = defaultDailyLimit,
                    Status = spec.Status,
                    Version = 1,
                    CreatedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc
                };

                _dbContext.Accounts.Add(account);
                await _dbContext.SaveChangesAsync(cancellationToken);

                _dbContext.AuditLogs.Add(new AuditLog
                {
                    PublicId = Guid.NewGuid(),
                    EventType = "ACCOUNT_CREATED",
                    EntityType = "Account",
                    EntityPublicId = account.PublicId.ToString("D"),
                    ActorCustomerId = null,
                    ActorType = AuditActorType.SYSTEM,
                    Outcome = AuditOutcome.SUCCESS,
                    Metadata = $"{{\"source\":\"dev_seed\",\"accountType\":\"SAVINGS\",\"status\":\"{account.Status}\"}}",
                    CreatedAtUtc = nowUtc
                });
            }

            if (spec.OpeningBalance > 0m)
            {
                var openingExists = await _dbContext.Transactions
                    .AnyAsync(t => t.ReferenceNumber == spec.OpeningReference, cancellationToken);

                if (!openingExists)
                {
                    var balanceBefore = account.AvailableBalance;
                    var balanceAfter = balanceBefore + spec.OpeningBalance;

                    // Approved single-sided OPENING_BALANCE exception (NOT double-entry).
                    var openingTx = new Transaction
                    {
                        PublicId = Guid.NewGuid(),
                        ReferenceNumber = spec.OpeningReference,
                        TransactionType = TransactionType.OPENING_BALANCE,
                        SourceAccountId = null,
                        DestinationAccountId = account.Id,
                        Amount = spec.OpeningBalance,
                        Currency = currency,
                        Status = TransactionStatus.COMPLETED,
                        Description = "Development seed opening balance",
                        InitiatedAtUtc = nowUtc,
                        CompletedAtUtc = nowUtc
                    };

                    _dbContext.Transactions.Add(openingTx);
                    await _dbContext.SaveChangesAsync(cancellationToken);

                    _dbContext.TransactionEntries.Add(new TransactionEntry
                    {
                        TransactionId = openingTx.Id,
                        AccountId = account.Id,
                        EntryType = EntryType.CREDIT,
                        Amount = spec.OpeningBalance,
                        Currency = currency,
                        BalanceBefore = balanceBefore,
                        BalanceAfter = balanceAfter,
                        CreatedAtUtc = nowUtc
                    });

                    account.AvailableBalance = balanceAfter;
                    account.Version++;
                    account.UpdatedAtUtc = nowUtc;

                    await _dbContext.SaveChangesAsync(cancellationToken);
                }
            }
        }

        await transaction.CommitAsync(cancellationToken);
        _logger.LogInformation("Development database seeding completed idempotently.");
    }

    private sealed record SeedCustomerSpec(
        Guid CustomerPublicId,
        string FullName,
        string Email,
        string PhoneNumber,
        Guid AccountPublicId,
        string AccountNumber,
        AccountStatus Status,
        decimal OpeningBalance,
        string OpeningReference);
}
