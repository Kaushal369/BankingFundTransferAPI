using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Auth;
using BankingFundTransfer.Application.DTOs.Deposits;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Deposits;

/// <summary>
/// Verifies the HTTP pipeline contract for POST /api/v1/deposits (401, 403 for CUSTOMER,
/// 400 validation/header, 201 + X-Idempotent-Replay, 422 mismatch, 409 in-progress/duplicate ref,
/// 404 destination not found, 503 transient failure).
/// Real InnoDB locking & concurrency are tested in MySqlDepositConcurrencyTests.
/// </summary>
public class DepositEndpointsTests : IClassFixture<DepositEndpointsTests.TestFactory>
{
    private const string TestSigningKey = "IntegrationTest_DepositEndpoints_SigningKey_AtLeast_32_Bytes_2026!";
    private readonly TestFactory _factory;

    public DepositEndpointsTests(TestFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostDeposit_ShouldEnforceAdminAuthValidationAndIdempotencyHttpContract()
    {
        using var client = _factory.CreateClient();
        var validPayload = new InitiateDepositRequest("1000000000001002", 500m, "INR", "BANK_TRANSFER", "UTR-2026-001", "Initial top-up");

        // 1. Unauthenticated -> 401
        var unauth = await client.PostAsJsonAsync("/api/v1/deposits", validPayload);
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Register & login standard CUSTOMER -> 403 Forbidden (customers must never mint money)
        var custEmail = $"customer.{Guid.NewGuid():N}@example.com";
        var custPhone = $"+919{Random.Shared.Next(100000000, 999999999)}";
        await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest("Customer User", custEmail, custPhone, "Strong@Pass123"));
        var custLoginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(custEmail, "Strong@Pass123"));
        var custTokens = (await custLoginRes.Content.ReadFromJsonAsync<AuthTokenResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", custTokens.AccessToken);

        using var customerDepositReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload)
        };
        customerDepositReq.Headers.Add("Idempotency-Key", "cust-attempt-001");
        var customerDepositRes = await client.SendAsync(customerDepositReq);
        customerDepositRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Register a user, promote to ADMIN strictly via store (no public promotion endpoint), and login
        var adminEmail = $"admin.{Guid.NewGuid():N}@example.com";
        var adminPhone = $"+919{Random.Shared.Next(100000000, 999999999)}";
        await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest("Admin User", adminEmail, adminPhone, "Strong@Pass123"));
        _factory.PromoteToAdmin(adminEmail);

        client.DefaultRequestHeaders.Authorization = null;
        var adminLoginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(adminEmail, "Strong@Pass123"));
        var adminTokens = (await adminLoginRes.Content.ReadFromJsonAsync<AuthTokenResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminTokens.AccessToken);

        // 4. Missing Idempotency-Key -> 400
        (await client.PostAsJsonAsync("/api/v1/deposits", validPayload)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Invalid amount -> 400
        using var badAmountReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload with { Amount = 0m })
        };
        badAmountReq.Headers.Add("Idempotency-Key", "dep-bad-amount");
        (await client.SendAsync(badAmountReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 6. Invalid channel -> 400
        using var badChannelReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload with { DepositChannel = "CRYPTO" })
        };
        badChannelReq.Headers.Add("Idempotency-Key", "dep-bad-channel");
        (await client.SendAsync(badChannelReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 7. First valid call -> 201, X-Idempotent-Replay: false
        _factory.Executor.NextResult = new DepositExecutionResult(201, "{\"status\":\"COMPLETED\"}", false);
        using var firstReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload)
        };
        firstReq.Headers.Add("Idempotency-Key", "dep-key-001");
        var firstRes = await client.SendAsync(firstReq);
        firstRes.StatusCode.Should().Be(HttpStatusCode.Created);
        firstRes.Headers.GetValues("X-Idempotent-Replay").Should().ContainSingle("false");

        // 8. Duplicate key replay -> 201, X-Idempotent-Replay: true
        using var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload)
        };
        replayReq.Headers.Add("Idempotency-Key", "dep-key-001");
        var replayRes = await client.SendAsync(replayReq);
        replayRes.StatusCode.Should().Be(HttpStatusCode.Created);
        replayRes.Headers.GetValues("X-Idempotent-Replay").Should().ContainSingle("true");

        // 9. Same key, different payload -> 422
        using var mismatchReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload with { Amount = 999m })
        };
        mismatchReq.Headers.Add("Idempotency-Key", "dep-key-001");
        (await client.SendAsync(mismatchReq)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 10. In-progress lease -> 409 with Retry-After
        _factory.Executor.ForceInProgressKey = "dep-key-busy";
        using var busyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload)
        };
        busyReq.Headers.Add("Idempotency-Key", "dep-key-busy");
        var busyRes = await client.SendAsync(busyReq);
        busyRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
        busyRes.Headers.RetryAfter.Should().NotBeNull();

        // 11. Duplicate external reference -> 409 cached
        _factory.Executor.NextResult = DepositService.BuildProblemResult(409, "DUPLICATE_EXTERNAL_REFERENCE", "Duplicate ref.", false);
        using var dupRefReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload with { ExternalReference = "UTR-DUP" })
        };
        dupRefReq.Headers.Add("Idempotency-Key", "dep-key-409-ref");
        (await client.SendAsync(dupRefReq)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 12. Destination missing -> 404 cached
        _factory.Executor.NextResult = DepositService.BuildProblemResult(404, "DESTINATION_NOT_FOUND", "Not found.", false);
        using var notFoundReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload with { DestinationAccountNumber = "9999999999999999" })
        };
        notFoundReq.Headers.Add("Idempotency-Key", "dep-key-404");
        (await client.SendAsync(notFoundReq)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 13. Transient DB exhaustion -> 503
        _factory.Executor.NextResult = DepositService.BuildProblemResult(503, "DEPOSIT_TEMPORARILY_UNAVAILABLE", "Retry.", false);
        using var busyDbReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(validPayload with { ExternalReference = "UTR-503" })
        };
        busyDbReq.Headers.Add("Idempotency-Key", "dep-key-503");
        (await client.SendAsync(busyDbReq)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    public sealed class TestFactory : WebApplicationFactory<Program>
    {
        private readonly InMemoryStore _store = new();
        public StubDepositExecutor Executor { get; } = new();

        public void PromoteToAdmin(string email)
        {
            var customer = _store.Customers.Single(c => c.Email == email.Trim().ToLowerInvariant());
            customer.Role = CustomerRole.ADMIN;
        }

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
                services.RemoveAll<IRefreshTokenRepository>();
                services.RemoveAll<IAuditLogRepository>();
                services.RemoveAll<IUnitOfWork>();
                services.RemoveAll<IDepositExecutor>();

                services.AddSingleton(_store);
                services.AddSingleton<IDepositExecutor>(Executor);
                services.AddScoped<ICustomerRepository, FakeCustomerRepository>();
                services.AddScoped<IAccountRepository, FakeAccountRepository>();
                services.AddScoped<IDailyTransferLimitRepository, FakeDailyLimitRepository>();
                services.AddScoped<IRefreshTokenRepository, FakeRefreshTokenRepository>();
                services.AddScoped<IAuditLogRepository, FakeAuditLogRepository>();
                services.AddScoped<IUnitOfWork, FakeUnitOfWork>();
            });
        }
    }

    public sealed class StubDepositExecutor : IDepositExecutor
    {
        private readonly Dictionary<string, (string Hash, int StatusCode, string Body)> _cache = new();
        private readonly Dictionary<string, string> _pending = new();
        private ulong _nextId = 1;

        public string? ForceInProgressKey { get; set; }
        public DepositExecutionResult NextResult { get; set; } = new(201, "{\"status\":\"COMPLETED\"}", false);

        public Task<IdempotencyClaimResult> ClaimIdempotencyAsync(
            ulong adminCustomerId, string idempotencyKey, string requestHash, DateTime nowUtc, CancellationToken ct = default)
        {
            if (idempotencyKey == ForceInProgressKey)
            {
                return Task.FromResult(new IdempotencyClaimResult(IdempotencyClaimOutcome.InProgress));
            }

            var composite = $"{adminCustomerId}:DEPOSIT:{idempotencyKey}";
            if (_cache.TryGetValue(composite, out var entry))
            {
                if (entry.Hash != requestHash)
                {
                    return Task.FromResult(new IdempotencyClaimResult(IdempotencyClaimOutcome.HashMismatch));
                }

                return Task.FromResult(new IdempotencyClaimResult(
                    IdempotencyClaimOutcome.Replay,
                    CachedStatusCode: entry.StatusCode,
                    CachedResponseBody: entry.Body));
            }

            _pending[composite] = requestHash;
            return Task.FromResult(new IdempotencyClaimResult(IdempotencyClaimOutcome.Claimed, _nextId++, Guid.NewGuid()));
        }

        public Task<DepositExecutionResult> ExecuteFencedDepositAsync(
            ulong adminCustomerId, Guid adminPublicId, ulong idempotencyRecordId, Guid processingToken,
            InitiateDepositRequest request, CancellationToken ct = default)
        {
            var result = NextResult;
            if (result.StatusCode is 201 or 404 or 409 or 422)
            {
                var hash = DepositRequestHasher.ComputeCanonicalHash(request);
                var match = _pending.FirstOrDefault(p => p.Key.StartsWith($"{adminCustomerId}:DEPOSIT:") && p.Value == hash);
                if (match.Key is not null)
                {
                    _cache[match.Key] = (hash, result.StatusCode, result.ResponseBodyJson);
                }
            }

            return Task.FromResult(result);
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

        public Task<IReadOnlyList<Account>> GetByCustomerPublicIdAsNoTrackingAsync(Guid customerPublicId, AccountStatus? status = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Account>>(Array.Empty<Account>());

        public Task<Account?> GetOwnedByPublicIdAsNoTrackingAsync(Guid customerPublicId, Guid accountPublicId, CancellationToken ct = default)
            => Task.FromResult<Account?>(null);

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
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken ct = default) => action(ct);
    }
}
