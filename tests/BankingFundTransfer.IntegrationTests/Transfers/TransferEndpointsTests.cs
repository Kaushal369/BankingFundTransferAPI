using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Auth;
using BankingFundTransfer.Application.DTOs.Transfers;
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

namespace BankingFundTransfer.IntegrationTests.Transfers;

/// <summary>
/// Verifies the HTTP pipeline contract (auth, headers, validation, ProblemDetails, replay headers,
/// status codes 201/400/401/404/409/422/503). Does NOT prove InnoDB row-locking or concurrency —
/// see MySqlTransferConcurrencyTests for real MySQL 8.4 tests.
/// </summary>
public class TransferEndpointsTests : IClassFixture<TransferEndpointsTests.TestFactory>
{
    private const string TestSigningKey = "IntegrationTest_TransferEndpoints_SigningKey_AtLeast_32_Bytes_2026!";
    private readonly TestFactory _factory;

    public TransferEndpointsTests(TestFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostTransfer_ShouldEnforceAuthValidationAndIdempotencyHttpContract()
    {
        using var client = _factory.CreateClient();

        // 1. Unauthenticated -> 401
        var unauth = await client.PostAsJsonAsync(
            "/api/v1/transfers",
            new InitiateTransferRequest("1000000000001002", 100m, "INR"));
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Register & login caller
        var email = $"sender.{Guid.NewGuid():N}@example.com";
        var phone = $"+919{Random.Shared.Next(100000000, 999999999)}";
        await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest("Sender", email, phone, "Strong@Pass123"));
        var loginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Strong@Pass123"));
        var tokens = (await loginRes.Content.ReadFromJsonAsync<AuthTokenResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        // 2. Missing Idempotency-Key -> 400
        var missingKey = await client.PostAsJsonAsync(
            "/api/v1/transfers",
            new InitiateTransferRequest("1000000000001002", 100m, "INR"));
        missingKey.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Invalid amount -> 400
        using var badAmountReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers")
        {
            Content = JsonContent.Create(new InitiateTransferRequest("1000000000001002", 0m, "INR"))
        };
        badAmountReq.Headers.Add("Idempotency-Key", "bad-amount-key");
        (await client.SendAsync(badAmountReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. First valid call -> 201, X-Idempotent-Replay: false
        _factory.Executor.NextResult = new TransferExecutionResult(201, "{\"status\":\"COMPLETED\"}", false);
        using var firstReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers")
        {
            Content = JsonContent.Create(new InitiateTransferRequest("1000000000001002", 100m, "INR", "Test"))
        };
        firstReq.Headers.Add("Idempotency-Key", "tx-key-001");
        var firstRes = await client.SendAsync(firstReq);
        firstRes.StatusCode.Should().Be(HttpStatusCode.Created);
        firstRes.Headers.GetValues("X-Idempotent-Replay").Should().ContainSingle("false");

        // 5. Duplicate key -> 201 replay, X-Idempotent-Replay: true
        using var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers")
        {
            Content = JsonContent.Create(new InitiateTransferRequest("1000000000001002", 100m, "INR", "Test"))
        };
        replayReq.Headers.Add("Idempotency-Key", "tx-key-001");
        var replayRes = await client.SendAsync(replayReq);
        replayRes.StatusCode.Should().Be(HttpStatusCode.Created);
        replayRes.Headers.GetValues("X-Idempotent-Replay").Should().ContainSingle("true");

        // 6. Same key, different payload -> 422
        using var mismatchReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers")
        {
            Content = JsonContent.Create(new InitiateTransferRequest("1000000000001002", 200m, "INR", "Test"))
        };
        mismatchReq.Headers.Add("Idempotency-Key", "tx-key-001");
        (await client.SendAsync(mismatchReq)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 7. In-progress lease -> 409 with Retry-After
        _factory.Executor.ForceInProgressKey = "tx-key-busy";
        using var busyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers")
        {
            Content = JsonContent.Create(new InitiateTransferRequest("1000000000001002", 50m, "INR"))
        };
        busyReq.Headers.Add("Idempotency-Key", "tx-key-busy");
        var busyRes = await client.SendAsync(busyReq);
        busyRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
        busyRes.Headers.RetryAfter.Should().NotBeNull();

        // 8. Destination missing -> 404 cached
        _factory.Executor.NextResult = TransferService.BuildProblemResult(404, "DESTINATION_NOT_FOUND", "Not found.", false);
        using var notFoundReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers")
        {
            Content = JsonContent.Create(new InitiateTransferRequest("9999999999999999", 50m, "INR"))
        };
        notFoundReq.Headers.Add("Idempotency-Key", "tx-key-404");
        (await client.SendAsync(notFoundReq)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 9. Transient DB exhaustion -> 503
        _factory.Executor.NextResult = TransferService.BuildProblemResult(503, "TRANSFER_TEMPORARILY_UNAVAILABLE", "Retry.", false);
        using var busyDbReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers")
        {
            Content = JsonContent.Create(new InitiateTransferRequest("1000000000001002", 50m, "INR"))
        };
        busyDbReq.Headers.Add("Idempotency-Key", "tx-key-503");
        (await client.SendAsync(busyDbReq)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    public sealed class TestFactory : WebApplicationFactory<Program>
    {
        private readonly InMemoryStore _store = new();
        public StubTransferExecutor Executor { get; } = new();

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
                services.RemoveAll<ITransferExecutor>();

                services.AddSingleton(_store);
                services.AddSingleton<ITransferExecutor>(Executor);
                services.AddScoped<ICustomerRepository, FakeCustomerRepository>();
                services.AddScoped<IAccountRepository, FakeAccountRepository>();
                services.AddScoped<IDailyTransferLimitRepository, FakeDailyLimitRepository>();
                services.AddScoped<IRefreshTokenRepository, FakeRefreshTokenRepository>();
                services.AddScoped<IAuditLogRepository, FakeAuditLogRepository>();
                services.AddScoped<IUnitOfWork, FakeUnitOfWork>();
            });
        }
    }

    public sealed class StubTransferExecutor : ITransferExecutor
    {
        private readonly Dictionary<string, (string Hash, int StatusCode, string Body)> _cache = new();
        private ulong _nextId = 1;

        public string? ForceInProgressKey { get; set; }
        public TransferExecutionResult NextResult { get; set; } = new(201, "{\"status\":\"COMPLETED\"}", false);

        public Task<IdempotencyClaimResult> ClaimIdempotencyAsync(
            ulong customerId, string idempotencyKey, string requestHash, DateTime nowUtc, CancellationToken ct = default)
        {
            if (idempotencyKey == ForceInProgressKey)
            {
                return Task.FromResult(new IdempotencyClaimResult(IdempotencyClaimOutcome.InProgress));
            }

            var composite = $"{customerId}:{idempotencyKey}";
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

        private readonly Dictionary<string, string> _pending = new();

        public Task<TransferExecutionResult> ExecuteFencedTransferAsync(
            ulong customerId, ulong idempotencyRecordId, Guid processingToken, InitiateTransferRequest request, CancellationToken ct = default)
        {
            var result = NextResult;
            if (result.StatusCode is 201 or 404 or 422)
            {
                var hash = TransferRequestHasher.ComputeCanonicalHash(request);
                var match = _pending.FirstOrDefault(p => p.Key.StartsWith($"{customerId}:") && p.Value == hash);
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
