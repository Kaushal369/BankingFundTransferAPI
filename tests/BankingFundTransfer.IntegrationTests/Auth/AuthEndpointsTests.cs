using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Auth;
using BankingFundTransfer.Domain.Entities;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Auth;

public class AuthEndpointsTests : IClassFixture<AuthEndpointsTests.AuthTestFactory>
{
    private const string TestSigningKey = "IntegrationTest_SuperSecret_SigningKey_AtLeast_32_Bytes_2026!";

    private readonly AuthTestFactory _factory;

    public AuthEndpointsTests(AuthTestFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task FullAuthLifecycle_RegisterLoginRotateReuseAndLogout_ShouldEnforceSecurityRules()
    {
        using var client = _factory.CreateClient();
        var email = $"user.{Guid.NewGuid():N}@example.com";
        var phone = $"+919{Random.Shared.Next(100000000, 999999999)}";

        // 1. Register
        var registerRes = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("Test Customer", email, phone, "Strong@Pass123"));
        registerRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var registered = await registerRes.Content.ReadFromJsonAsync<RegisterResponse>();
        registered.Should().NotBeNull();
        registered!.DefaultAccount.AccountType.Should().Be("SAVINGS");
        registered.DefaultAccount.MaskedAccountNumber.Should().StartWith("****");

        // 2. Duplicate register -> 409
        var dupRes = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("Test Customer", email, phone, "Strong@Pass123"));
        dupRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 3. Invalid login -> 401
        var badLoginRes = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, "Wrong@Pass123"));
        badLoginRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 4. Valid login -> 200
        var loginRes = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, "Strong@Pass123"));
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var loginTokens = await loginRes.Content.ReadFromJsonAsync<AuthTokenResponse>();
        loginTokens.Should().NotBeNull();

        // 5. Refresh rotation -> 200
        var refreshRes = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh-token",
            new RefreshTokenRequest(loginTokens!.RefreshToken));
        refreshRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotatedTokens = await refreshRes.Content.ReadFromJsonAsync<AuthTokenResponse>();
        rotatedTokens!.RefreshToken.Should().NotBe(loginTokens.RefreshToken);

        // 6. Reuse revoked original token -> 401 AND revokes rotated sibling!
        var reuseRes = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh-token",
            new RefreshTokenRequest(loginTokens.RefreshToken));
        reuseRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var siblingAfterReuseRes = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh-token",
            new RefreshTokenRequest(rotatedTokens.RefreshToken));
        siblingAfterReuseRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 7. Re-login and logout (requires valid Bearer JWT)
        var reloginRes = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, "Strong@Pass123"));
        var reloginTokens = await reloginRes.Content.ReadFromJsonAsync<AuthTokenResponse>();

        // Without JWT -> 401
        var unauthLogout = await client.PostAsJsonAsync(
            "/api/v1/auth/logout",
            new LogoutRequest(reloginTokens!.RefreshToken));
        unauthLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // With valid JWT -> 204
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reloginTokens.AccessToken);
        var logoutRes = await client.PostAsJsonAsync(
            "/api/v1/auth/logout",
            new LogoutRequest(reloginTokens.RefreshToken));
        logoutRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Refresh after logout -> 401
        var afterLogoutRefresh = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh-token",
            new RefreshTokenRequest(reloginTokens.RefreshToken));
        afterLogoutRefresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_ShouldRejectExpiredJwtToken()
    {
        using var client = _factory.CreateClient();
        var expiredJwt = CreateExpiredJwt();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expiredJwt);

        var res = await client.PostAsJsonAsync("/api/v1/auth/logout", new LogoutRequest("some-token"));
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static string CreateExpiredJwt()
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var past = DateTime.UtcNow.AddHours(-2);

        var token = new JwtSecurityToken(
            issuer: "BankingFundTransferAPI",
            audience: "BankingFundTransferAPI.Clients",
            claims: new[] { new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString("D")) },
            notBefore: past,
            expires: past.AddMinutes(15),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public sealed class AuthTestFactory : WebApplicationFactory<Program>
    {
        private readonly InMemoryAuthStore _store = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Server=127.0.0.1;Port=3306;Database=test_unused;User Id=test;Password=test;",
                    ["Jwt:Issuer"] = "BankingFundTransferAPI",
                    ["Jwt:Audience"] = "BankingFundTransferAPI.Clients",
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Jwt:AccessTokenExpiryMinutes"] = "15",
                    ["Jwt:RefreshTokenExpiryDays"] = "7",
                    ["RateLimiting:AuthPermitLimit"] = "50"
                });
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ICustomerRepository>();
                services.RemoveAll<IAccountRepository>();
                services.RemoveAll<IRefreshTokenRepository>();
                services.RemoveAll<IAuditLogRepository>();
                services.RemoveAll<IUnitOfWork>();

                services.AddSingleton(_store);
                services.AddScoped<ICustomerRepository, FakeCustomerRepository>();
                services.AddScoped<IAccountRepository, FakeAccountRepository>();
                services.AddScoped<IRefreshTokenRepository, FakeRefreshTokenRepository>();
                services.AddScoped<IAuditLogRepository, FakeAuditLogRepository>();
                services.AddScoped<IUnitOfWork, FakeUnitOfWork>();
            });
        }
    }

    private sealed class InMemoryAuthStore
    {
        public ulong NextCustomerId { get; set; } = 1;
        public ulong NextAccountId { get; set; } = 1;
        public ulong NextRefreshId { get; set; } = 1;
        public List<Customer> Customers { get; } = new();
        public List<Account> Accounts { get; } = new();
        public List<RefreshToken> RefreshTokens { get; } = new();
        public List<AuditLog> AuditLogs { get; } = new();
    }

    private sealed class FakeCustomerRepository(InMemoryAuthStore store) : ICustomerRepository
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

    private sealed class FakeAccountRepository(InMemoryAuthStore store) : IAccountRepository
    {
        public Task<bool> ExistsByAccountNumberAsync(string accountNumber, CancellationToken ct = default)
            => Task.FromResult(store.Accounts.Any(a => a.AccountNumber == accountNumber));

        public Task<IReadOnlyList<Account>> GetByCustomerPublicIdAsNoTrackingAsync(
            Guid customerPublicId,
            BankingFundTransfer.Domain.Enums.AccountStatus? status = null,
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

    private sealed class FakeRefreshTokenRepository(InMemoryAuthStore store) : IRefreshTokenRepository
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

    private sealed class FakeAuditLogRepository(InMemoryAuthStore store) : IAuditLogRepository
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
