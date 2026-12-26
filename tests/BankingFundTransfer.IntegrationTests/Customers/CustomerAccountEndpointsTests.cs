using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Accounts;
using BankingFundTransfer.Application.DTOs.Auth;
using BankingFundTransfer.Application.DTOs.Customers;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Customers;

public class CustomerAccountEndpointsTests : IClassFixture<CustomerAccountEndpointsTests.TestFactory>
{
    private const string TestSigningKey = "IntegrationTest_CustomerAccount_SigningKey_AtLeast_32_Bytes_2026!";
    private readonly TestFactory _factory;

    public CustomerAccountEndpointsTests(TestFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Endpoints_WithoutJwt_ShouldReturn401()
    {
        using var client = _factory.CreateClient();
        var someId = Guid.NewGuid();

        (await client.GetAsync("/api/v1/customers/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/v1/accounts")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync($"/api/v1/accounts/{someId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync($"/api/v1/accounts/{someId}/balance")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CustomerAndAccounts_ShouldEnforceOwnership_HideSecrets_AndReturn404OnCrossCustomerAccess()
    {
        using var client = _factory.CreateClient();

        // Register Customer A and Customer B
        var regA = await RegisterAndLoginAsync(client, "aarav.api@example.com", "+919811111111", "Strong@Pass123");
        var regB = await RegisterAndLoginAsync(client, "priya.api@example.com", "+919822222222", "Strong@Pass123");

        // Authenticate as Customer A
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", regA.AccessToken);

        // 1. Customer profile returns 200 and exposes NO sensitive fields
        var profileRes = await client.GetAsync("/api/v1/customers/me");
        profileRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawProfileJson = await profileRes.Content.ReadAsStringAsync();
        rawProfileJson.Should().NotContainEquivalentOf("passwordHash");
        rawProfileJson.Should().NotContainEquivalentOf("refreshToken");
        var profile = await profileRes.Content.ReadFromJsonAsync<CustomerProfileResponse>();
        profile!.CustomerId.Should().Be(regA.CustomerId);
        profile.Email.Should().Be("aarav.api@example.com");

        // 2. Accounts list returns ONLY Customer A's accounts (masked account numbers)
        var accountsRes = await client.GetAsync("/api/v1/accounts");
        accountsRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var accounts = await accountsRes.Content.ReadFromJsonAsync<List<AccountSummaryResponse>>();
        accounts.Should().HaveCount(1);
        accounts![0].AccountId.Should().Be(regA.AccountId);
        accounts[0].MaskedAccountNumber.Should().StartWith("****");

        // Invalid status filter -> 400
        var invalidFilterRes = await client.GetAsync("/api/v1/accounts?status=INVALID_STATUS");
        invalidFilterRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Account details for owned account -> 200
        var detailsRes = await client.GetAsync($"/api/v1/accounts/{regA.AccountId}");
        detailsRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var details = await detailsRes.Content.ReadFromJsonAsync<AccountDetailsResponse>();
        details!.AccountId.Should().Be(regA.AccountId);
        details.DailyTransferLimitAmount.Should().Be(200000.00m);
        details.DailyUsedAmount.Should().Be(0.00m);
        details.DailyRemainingAmount.Should().Be(200000.00m);

        // 4. Balance enquiry for owned account -> 200
        var balanceRes = await client.GetAsync($"/api/v1/accounts/{regA.AccountId}/balance");
        balanceRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var balance = await balanceRes.Content.ReadFromJsonAsync<AccountBalanceResponse>();
        balance!.AvailableBalance.Should().Be(0.00m);
        balance.Currency.Should().Be("INR");

        // 5. Missing account -> 404
        var missingId = Guid.NewGuid();
        (await client.GetAsync($"/api/v1/accounts/{missingId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"/api/v1/accounts/{missingId}/balance")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 6. Cross-customer access to Customer B's account -> 404
        (await client.GetAsync($"/api/v1/accounts/{regB.AccountId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"/api/v1/accounts/{regB.AccountId}/balance")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 7. Invalid GUID format -> 400
        (await client.GetAsync("/api/v1/accounts/not-a-guid")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static async Task<(Guid CustomerId, Guid AccountId, string AccessToken)> RegisterAndLoginAsync(
        HttpClient client,
        string email,
        string phone,
        string password)
    {
        var regRes = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("Customer", email, phone, password));
        regRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var registered = (await regRes.Content.ReadFromJsonAsync<RegisterResponse>())!;

        var loginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = (await loginRes.Content.ReadFromJsonAsync<AuthTokenResponse>())!;

        return (registered.CustomerId, registered.DefaultAccount.AccountId, tokens.AccessToken);
    }

    public sealed class TestFactory : WebApplicationFactory<Program>
    {
        private readonly InMemoryStore _store = new();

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

                services.AddSingleton(_store);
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

    private sealed class InMemoryStore
    {
        public ulong NextCustomerId { get; set; } = 1;
        public ulong NextAccountId { get; set; } = 1;
        public ulong NextRefreshId { get; set; } = 1;
        public List<Customer> Customers { get; } = new();
        public List<Account> Accounts { get; } = new();
        public List<RefreshToken> RefreshTokens { get; } = new();
        public List<AuditLog> AuditLogs { get; } = new();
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

        public Task<IReadOnlyList<Account>> GetByCustomerPublicIdAsNoTrackingAsync(
            Guid customerPublicId,
            AccountStatus? status = null,
            CancellationToken ct = default)
        {
            var customer = store.Customers.FirstOrDefault(c => c.PublicId == customerPublicId);
            if (customer is null)
            {
                return Task.FromResult<IReadOnlyList<Account>>(Array.Empty<Account>());
            }

            var query = store.Accounts.Where(a => a.CustomerId == customer.Id);
            if (status.HasValue)
            {
                query = query.Where(a => a.Status == status.Value);
            }

            return Task.FromResult<IReadOnlyList<Account>>(query.ToList());
        }

        public Task<Account?> GetOwnedByPublicIdAsNoTrackingAsync(
            Guid customerPublicId,
            Guid accountPublicId,
            CancellationToken ct = default)
        {
            var customer = store.Customers.FirstOrDefault(c => c.PublicId == customerPublicId);
            if (customer is null)
            {
                return Task.FromResult<Account?>(null);
            }

            return Task.FromResult(
                store.Accounts.FirstOrDefault(a => a.PublicId == accountPublicId && a.CustomerId == customer.Id));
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

    private sealed class FakeTransactionReadRepository : ITransactionReadRepository
    {
        public Task<(IReadOnlyList<TransactionReadProjection> Items, int TotalCount)> GetAccountTransactionsAsNoTrackingAsync(
            BankingFundTransfer.Application.Common.Interfaces.TransactionHistoryFilter filter, CancellationToken ct = default)
            => Task.FromResult<(IReadOnlyList<TransactionReadProjection>, int)>((Array.Empty<TransactionReadProjection>(), 0));

        public Task<TransactionReadProjection?> GetOwnedTransactionDetailsAsNoTrackingAsync(
            Guid customerPublicId, Guid transactionPublicId, CancellationToken ct = default)
            => Task.FromResult<TransactionReadProjection?>(null);
    }

    private sealed class FakeRefreshTokenRepository(InMemoryStore store) : IRefreshTokenRepository
    {
        public Task<RefreshToken?> GetByHashWithCustomerAsync(string tokenHash, CancellationToken ct = default)
        {
            var token = store.RefreshTokens.FirstOrDefault(r => r.TokenHash == tokenHash);
            if (token is not null)
            {
                token.Customer = store.Customers.First(c => c.Id == token.CustomerId);
            }
            return Task.FromResult(token);
        }

        public Task<IReadOnlyList<RefreshToken>> GetActiveByFamilyAsync(Guid tokenFamilyId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<RefreshToken>>(
                store.RefreshTokens.Where(r => r.TokenFamilyId == tokenFamilyId && r.RevokedAtUtc == null).ToList());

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

        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken ct = default)
            => action(ct);
    }
}
