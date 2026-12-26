using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Auth;
using BankingFundTransfer.Application.DTOs.Transactions;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Transactions;

public class TransactionEndpointsTests : IClassFixture<TransactionEndpointsTests.TestFactory>
{
    private const string TestSigningKey = "IntegrationTest_TransactionEndpoints_SigningKey_AtLeast_32_Bytes_2026!";
    private readonly TestFactory _factory;

    public TransactionEndpointsTests(TestFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Endpoints_WithoutJwt_ShouldReturn401()
    {
        using var client = _factory.CreateClient();
        (await client.GetAsync($"/api/v1/accounts/{Guid.NewGuid()}/transactions")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync($"/api/v1/transactions/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task HistoryAndDetails_ShouldSupportFilteringPaginationOwnershipAndMasking()
    {
        using var client = _factory.CreateClient();

        var userA = await RegisterAndLoginAsync(client, "txa@example.com", "+919711111111", "Aarav Sharma");
        var userB = await RegisterAndLoginAsync(client, "txb@example.com", "+919722222222", "Priya Nair");
        var userC = await RegisterAndLoginAsync(client, "txc@example.com", "+919733333333", "Third User");

        var fullAccA = _factory.Store.Accounts.First(a => a.PublicId == userA.AccountId);
        var fullAccB = _factory.Store.Accounts.First(a => a.PublicId == userB.AccountId);

        var t1 = new SeededTx(Guid.NewGuid(), "TXN-001", TransactionType.TRANSFER, TransactionStatus.COMPLETED,
            fullAccA.Id, fullAccB.Id, userA.CustomerId, userB.CustomerId, "Aarav Sharma", fullAccA.AccountNumber,
            "Priya Nair", fullAccB.AccountNumber, 500.00m, "INR", "Rent", null,
            new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc), 1000m, 500m, 200m, 700m);

        var t2 = new SeededTx(Guid.NewGuid(), "TXN-002", TransactionType.TRANSFER, TransactionStatus.FAILED,
            fullAccA.Id, fullAccB.Id, userA.CustomerId, userB.CustomerId, "Aarav Sharma", fullAccA.AccountNumber,
            "Priya Nair", fullAccB.AccountNumber, 900.00m, "INR", "Too high", "Insufficient available balance.",
            new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc), null, null, null, null);

        var t3 = new SeededTx(Guid.NewGuid(), "TXN-003", TransactionType.OPENING_BALANCE, TransactionStatus.COMPLETED,
            null, fullAccA.Id, null, userA.CustomerId, null, null,
            "Aarav Sharma", fullAccA.AccountNumber, 1000.00m, "INR", "Opening", null,
            new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc), null, null, 0m, 1000m);

        _factory.Store.SeededTransactions.Clear();
        _factory.Store.SeededTransactions.AddRange(new[] { t1, t2, t3 });

        // Authenticate as User A (sender of t1/t2, owner of t3)
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);

        // 1. History default page (sorted CreatedAtUtc desc: t2, t1, t3)
        var historyRes = await client.GetAsync($"/api/v1/accounts/{userA.AccountId}/transactions");
        historyRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawHistory = await historyRes.Content.ReadAsStringAsync();
        rawHistory.Should().NotContain(fullAccB.AccountNumber); // full counterparty number must NEVER leak

        var history = await historyRes.Content.ReadFromJsonAsync<PagedResponse<TransactionHistoryItemResponse>>();
        history!.TotalCount.Should().Be(3);
        history.Items.Select(i => i.ReferenceNumber).Should().Equal("TXN-002", "TXN-001", "TXN-003");
        history.Items[1].Direction.Should().Be("DEBIT");
        history.Items[1].CounterpartyName.Should().Be("Priya Nair");
        history.Items[1].CounterpartyMaskedAccountNumber.Should().StartWith("****");
        history.Items[0].FailureReason.Should().Be("Insufficient available balance.");
        history.Items[0].BalanceBefore.Should().BeNull();

        // 2. Pagination (pageSize=1, pageNumber=2 -> t1)
        var page2 = await client.GetFromJsonAsync<PagedResponse<TransactionHistoryItemResponse>>(
            $"/api/v1/accounts/{userA.AccountId}/transactions?pageNumber=2&pageSize=1");
        page2!.TotalPages.Should().Be(3);
        page2.HasPreviousPage.Should().BeTrue();
        page2.HasNextPage.Should().BeTrue();
        page2.Items.Should().ContainSingle(i => i.ReferenceNumber == "TXN-001");

        // 3. Date-range, type & status filters
        var filtered = await client.GetFromJsonAsync<PagedResponse<TransactionHistoryItemResponse>>(
            $"/api/v1/accounts/{userA.AccountId}/transactions?startDate=2026-12-20T00:00:00Z&endDate=2026-12-21T00:00:00Z&transactionType=TRANSFER&status=COMPLETED");
        filtered!.Items.Should().ContainSingle(i => i.ReferenceNumber == "TXN-001");

        // 4. Empty history for User C
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userC.AccessToken);
        var emptyHistory = await client.GetFromJsonAsync<PagedResponse<TransactionHistoryItemResponse>>(
            $"/api/v1/accounts/{userC.AccountId}/transactions");
        emptyHistory!.TotalCount.Should().Be(0);
        emptyHistory.Items.Should().BeEmpty();

        // 5. Cross-customer history -> 404
        (await client.GetAsync($"/api/v1/accounts/{userA.AccountId}/transactions")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 6. Cross-customer transaction details -> 404 (User C is neither sender nor receiver)
        (await client.GetAsync($"/api/v1/transactions/{t1.PublicId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 7. Invalid pagination / date range / GUID -> 400
        (await client.GetAsync($"/api/v1/accounts/{userC.AccountId}/transactions?pageNumber=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync($"/api/v1/accounts/{userC.AccountId}/transactions?pageSize=101")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync($"/api/v1/accounts/{userC.AccountId}/transactions?startDate=2026-12-26T00:00:00Z&endDate=2026-12-20T00:00:00Z")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/v1/transactions/not-a-guid")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 8. Missing transaction -> 404
        (await client.GetAsync($"/api/v1/transactions/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 9. Details for receiver (User B) -> CREDIT direction, masked sender, ONLY receiver's balance snapshots
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userB.AccessToken);
        var detailBRes = await client.GetAsync($"/api/v1/transactions/{t1.PublicId}");
        detailBRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawDetailB = await detailBRes.Content.ReadAsStringAsync();
        rawDetailB.Should().NotContain(fullAccA.AccountNumber);
        var detailB = await detailBRes.Content.ReadFromJsonAsync<TransactionDetailsResponse>();
        detailB!.Direction.Should().Be("CREDIT");
        detailB.CounterpartyName.Should().Be("Aarav Sharma");
        detailB.CounterpartyMaskedAccountNumber.Should().StartWith("****");
        detailB.BalanceBefore.Should().Be(200m);
        detailB.BalanceAfter.Should().Be(700m);
    }

    private static async Task<(Guid CustomerId, Guid AccountId, string AccessToken)> RegisterAndLoginAsync(
        HttpClient client, string email, string phone, string fullName)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(fullName, email, phone, "Strong@Pass123"));
        reg.StatusCode.Should().Be(HttpStatusCode.Created);
        var registered = (await reg.Content.ReadFromJsonAsync<RegisterResponse>())!;

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Strong@Pass123"));
        var tokens = (await login.Content.ReadFromJsonAsync<AuthTokenResponse>())!;
        return (registered.CustomerId, registered.DefaultAccount.AccountId, tokens.AccessToken);
    }

    public sealed record SeededTx(
        Guid PublicId, string ReferenceNumber, TransactionType Type, TransactionStatus Status,
        ulong? SourceAccountId, ulong DestAccountId, Guid? SourceCustomerPublicId, Guid DestCustomerPublicId,
        string? SourceName, string? SourceAccountNumber, string DestName, string DestAccountNumber,
        decimal Amount, string Currency, string? Description, string? FailureReason, DateTime CreatedAtUtc,
        decimal? SourceBefore, decimal? SourceAfter, decimal? DestBefore, decimal? DestAfter);

    public sealed class TestFactory : WebApplicationFactory<Program>
    {
        public InMemoryStore Store { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Server=127.0.0.1;Port=3306;Database=test_unused;User Id=test;Password=test;",
                    ["Jwt:Issuer"] = "BankingFundTransferAPI",
                    ["Jwt:Audience"] = "BankingFundTransferAPI.Clients",
                    ["Jwt:SigningKey"] = TestSigningKey
                });
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ICustomerRepository>();
                services.RemoveAll<IAccountRepository>();
                services.RemoveAll<IDailyTransferLimitRepository>();
                services.RemoveAll<ITransactionReadRepository>();
                services.RemoveAll<IRefreshTokenRepository>();
                services.RemoveAll<IAuditLogRepository>();
                services.RemoveAll<IUnitOfWork>();

                services.AddSingleton(Store);
                services.AddScoped<ICustomerRepository, FakeCustomerRepository>();
                services.AddScoped<IAccountRepository, FakeAccountRepository>();
                services.AddScoped<IDailyTransferLimitRepository, FakeDailyLimitRepository>();
                services.AddScoped<ITransactionReadRepository, FakeTransactionReadRepository>();
                services.AddScoped<IRefreshTokenRepository, FakeRefreshTokenRepository>();
                services.AddScoped<IAuditLogRepository, FakeAuditLogRepository>();
                services.AddScoped<IUnitOfWork, FakeUnitOfWork>();
            });
        }
    }

    public sealed class InMemoryStore
    {
        public ulong NextCustomerId { get; set; } = 1;
        public ulong NextAccountId { get; set; } = 1;
        public ulong NextRefreshId { get; set; } = 1;
        public List<Customer> Customers { get; } = new();
        public List<Account> Accounts { get; } = new();
        public List<RefreshToken> RefreshTokens { get; } = new();
        public List<AuditLog> AuditLogs { get; } = new();
        public List<SeededTx> SeededTransactions { get; } = new();
    }

    private sealed class FakeTransactionReadRepository(InMemoryStore store) : ITransactionReadRepository
    {
        public Task<(IReadOnlyList<TransactionReadProjection> Items, int TotalCount)> GetAccountTransactionsAsNoTrackingAsync(
            TransactionHistoryFilter filter, CancellationToken ct = default)
        {
            var q = store.SeededTransactions
                .Where(t => t.SourceAccountId == filter.AccountId || t.DestAccountId == filter.AccountId);

            if (filter.StartDateUtc.HasValue) q = q.Where(t => t.CreatedAtUtc >= filter.StartDateUtc.Value);
            if (filter.EndDateUtc.HasValue) q = q.Where(t => t.CreatedAtUtc <= filter.EndDateUtc.Value);
            if (filter.TransactionType.HasValue) q = q.Where(t => t.Type == filter.TransactionType.Value);
            if (filter.Status.HasValue) q = q.Where(t => t.Status == filter.Status.Value);

            var ordered = q.OrderByDescending(t => t.CreatedAtUtc).ToList();
            var total = ordered.Count;
            var page = ordered
                .Skip((filter.PageNumber - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .Select(t => ToProjection(t, t.SourceAccountId == filter.AccountId))
                .ToList();

            return Task.FromResult<(IReadOnlyList<TransactionReadProjection>, int)>((page, total));
        }

        public Task<TransactionReadProjection?> GetOwnedTransactionDetailsAsNoTrackingAsync(
            Guid customerPublicId, Guid transactionPublicId, CancellationToken ct = default)
        {
            var tx = store.SeededTransactions.FirstOrDefault(t =>
                t.PublicId == transactionPublicId &&
                (t.SourceCustomerPublicId == customerPublicId || t.DestCustomerPublicId == customerPublicId));

            return Task.FromResult(tx is null ? null : ToProjection(tx, tx.SourceCustomerPublicId == customerPublicId));
        }

        private static TransactionReadProjection ToProjection(SeededTx t, bool isDebit) => new(
            t.PublicId, t.ReferenceNumber, t.Type, t.Status, isDebit ? "DEBIT" : "CREDIT",
            t.Amount, t.Currency, t.Description,
            isDebit ? t.DestName : t.SourceName,
            isDebit ? t.DestAccountNumber : t.SourceAccountNumber,
            isDebit ? t.SourceBefore : t.DestBefore,
            isDebit ? t.SourceAfter : t.DestAfter,
            t.FailureReason, t.CreatedAtUtc, t.Status == TransactionStatus.PENDING ? null : t.CreatedAtUtc);
    }

    private sealed class FakeCustomerRepository(InMemoryStore store) : ICustomerRepository
    {
        public Task<Customer?> GetByEmailAsync(string normalizedEmail, CancellationToken ct = default)
            => Task.FromResult(store.Customers.FirstOrDefault(c => c.Email == normalizedEmail));
        public Task<Customer?> GetByPublicIdAsync(Guid publicId, CancellationToken ct = default)
            => Task.FromResult(store.Customers.FirstOrDefault(c => c.PublicId == publicId));
        public Task<Customer?> GetByPublicIdAsNoTrackingAsync(Guid publicId, CancellationToken ct = default)
            => Task.FromResult(store.Customers.FirstOrDefault(c => c.PublicId == publicId));
        public Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken ct = default)
            => Task.FromResult(store.Customers.Any(c => c.Email == normalizedEmail));
        public Task<bool> ExistsByPhoneNumberAsync(string phoneNumber, CancellationToken ct = default)
            => Task.FromResult(store.Customers.Any(c => c.PhoneNumber == phoneNumber));
        public Task AddAsync(Customer customer, CancellationToken ct = default)
        {
            customer.Id = store.NextCustomerId++;
            store.Customers.Add(customer);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAccountRepository(InMemoryStore store) : IAccountRepository
    {
        public Task<bool> ExistsByAccountNumberAsync(string accountNumber, CancellationToken ct = default)
            => Task.FromResult(store.Accounts.Any(a => a.AccountNumber == accountNumber));
        public Task<IReadOnlyList<Account>> GetByCustomerPublicIdAsNoTrackingAsync(Guid customerPublicId, AccountStatus? status = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Account>>(Array.Empty<Account>());
        public Task<Account?> GetOwnedByPublicIdAsNoTrackingAsync(Guid customerPublicId, Guid accountPublicId, CancellationToken ct = default)
        {
            var customer = store.Customers.FirstOrDefault(c => c.PublicId == customerPublicId);
            if (customer is null) return Task.FromResult<Account?>(null);
            return Task.FromResult(store.Accounts.FirstOrDefault(a => a.PublicId == accountPublicId && a.CustomerId == customer.Id));
        }
        public Task AddAsync(Account account, CancellationToken ct = default)
        {
            account.Id = store.NextAccountId++;
            store.Accounts.Add(account);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDailyLimitRepository : IDailyTransferLimitRepository
    {
        public Task<decimal> GetUsedAmountAsNoTrackingAsync(ulong accountId, DateOnly businessDateLocal, CancellationToken ct = default)
            => Task.FromResult(0.00m);
    }

    private sealed class FakeRefreshTokenRepository(InMemoryStore store) : IRefreshTokenRepository
    {
        public Task<RefreshToken?> GetByHashWithCustomerAsync(string tokenHash, CancellationToken ct = default)
        {
            var token = store.RefreshTokens.FirstOrDefault(r => r.TokenHash == tokenHash);
            if (token is not null) token.Customer = store.Customers.First(c => c.Id == token.CustomerId);
            return Task.FromResult(token);
        }
        public Task<IReadOnlyList<RefreshToken>> GetActiveByFamilyAsync(Guid tokenFamilyId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<RefreshToken>>(store.RefreshTokens.Where(r => r.TokenFamilyId == tokenFamilyId && r.RevokedAtUtc == null).ToList());
        public Task AddAsync(RefreshToken refreshToken, CancellationToken ct = default)
        {
            refreshToken.Id = store.NextRefreshId++;
            store.RefreshTokens.Add(refreshToken);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAuditLogRepository(InMemoryStore store) : IAuditLogRepository
    {
        public Task AddAsync(AuditLog auditLog, CancellationToken ct = default)
        {
            store.AuditLogs.Add(auditLog);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken ct = default) => action(ct);
    }
}
