using System.Net;
using System.Net.Http.Json;
using BankingFundTransfer.API.Middleware;
using BankingFundTransfer.Application.DTOs.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Observability;

public class ObservabilityEndpointsTests
{
    private const string TestSigningKey = "IntegrationTest_Observability_SigningKey_AtLeast_32_Bytes_2026!";

    private static WebApplicationFactory<Program> CreateFactory(
        string environment = "Production",
        string? connectionString = null,
        int authPermitLimit = 10)
    {
        var conn = connectionString
                   ?? "Server=127.0.0.1;Port=1;Database=unreachable_test;User Id=secret_user;Password=SUPER_SECRET_PASSWORD;Connection Timeout=1;";

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = conn,
                        ["Jwt:Issuer"] = "BankingFundTransferAPI",
                        ["Jwt:Audience"] = "BankingFundTransferAPI.Clients",
                        ["Jwt:SigningKey"] = TestSigningKey,
                        ["RateLimiting:AuthPermitLimit"] = authPermitLimit.ToString(),
                        ["RateLimiting:AuthWindowSeconds"] = "60"
                    });
                });
            });
    }

    [Fact]
    public async Task CorrelationIdAndSecurityHeaders_ShouldBePresentOnResponses()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // Generated when missing
        var res1 = await client.GetAsync("/health/live");
        res1.StatusCode.Should().Be(HttpStatusCode.OK);
        var generated = res1.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single();
        Guid.TryParse(generated, out _).Should().BeTrue();

        // Security headers
        res1.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle("nosniff");
        res1.Headers.GetValues("X-Frame-Options").Should().ContainSingle("DENY");
        res1.Headers.GetValues("Referrer-Policy").Should().ContainSingle("no-referrer");
        res1.Headers.Contains("Content-Security-Policy").Should().BeTrue();
        res1.Headers.Contains("X-Powered-By").Should().BeFalse();

        // Propagated when valid
        using var req2 = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        req2.Headers.Add(CorrelationIdMiddleware.HeaderName, "valid-corr-id-99");
        var res2 = await client.SendAsync(req2);
        res2.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Should().ContainSingle("valid-corr-id-99");

        // Replaced when malformed / too long
        using var req3 = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        req3.Headers.Add(CorrelationIdMiddleware.HeaderName, new string('x', 80));
        var res3 = await client.SendAsync(req3);
        var replaced = res3.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single();
        replaced.Length.Should().NotBe(80);
        Guid.TryParse(replaced, out _).Should().BeTrue();
    }

    [Fact]
    public async Task RateLimiting_OnAuthEndpoint_ShouldReturn429WithProblemDetails()
    {
        await using var factory = CreateFactory(authPermitLimit: 2);
        using var client = factory.CreateClient();

        var invalidPayload = new LoginRequest("invalid", "");

        var r1 = await client.PostAsJsonAsync("/api/v1/auth/login", invalidPayload);
        var r2 = await client.PostAsJsonAsync("/api/v1/auth/login", invalidPayload);
        var r3 = await client.PostAsJsonAsync("/api/v1/auth/login", invalidPayload);

        r1.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        r2.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        r3.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        r3.Headers.Contains(CorrelationIdMiddleware.HeaderName).Should().BeTrue();
        r3.Headers.GetValues("Cache-Control").Should().ContainSingle("no-store");

        var body = await r3.Content.ReadAsStringAsync();
        body.Should().Contain("RATE_LIMIT_EXCEEDED");
    }

    [Fact]
    public async Task HealthChecks_WhenDatabaseUnreachable_ShouldReturn503WithoutLeakingConnectionString()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        live.StatusCode.Should().Be(HttpStatusCode.OK);
        var liveBody = await live.Content.ReadAsStringAsync();
        liveBody.Should().Contain("Healthy");

        var ready = await client.GetAsync("/health/ready");
        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var readyBody = await ready.Content.ReadAsStringAsync();
        readyBody.Should().Contain("Unhealthy");
        readyBody.Should().Contain("database");
        readyBody.Should().NotContain("SUPER_SECRET_PASSWORD");
        readyBody.Should().NotContain("secret_user");
        readyBody.Should().NotContain("unreachable_test");

        var combined = await client.GetAsync("/health");
        combined.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Swagger_ShouldBeAvailableInDevelopment_AndHiddenInProduction()
    {
        await using var devFactory = CreateFactory(environment: "Development");
        using var devClient = devFactory.CreateClient();
        var devSwagger = await devClient.GetAsync("/swagger/v1/swagger.json");
        devSwagger.StatusCode.Should().Be(HttpStatusCode.OK);
        var swaggerJson = await devSwagger.Content.ReadAsStringAsync();
        swaggerJson.Should().Contain("\"Bearer\"");
        swaggerJson.Should().Contain("/api/v1/transfers");

        await using var prodFactory = CreateFactory(environment: "Production");
        using var prodClient = prodFactory.CreateClient();
        var prodSwagger = await prodClient.GetAsync("/swagger/v1/swagger.json");
        prodSwagger.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HealthReady_WhenLiveMySqlConfigured_ShouldReturn200Healthy()
    {
        var mysqlConn = Environment.GetEnvironmentVariable("BANKING_TEST_MYSQL_CONNECTION");
        if (string.IsNullOrWhiteSpace(mysqlConn))
        {
            return;
        }

        await using var factory = CreateFactory(connectionString: mysqlConn);
        using var client = factory.CreateClient();

        var ready = await client.GetAsync("/health/ready");
        ready.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await ready.Content.ReadAsStringAsync();
        body.Should().Contain("Healthy");
        body.Should().Contain("database");
    }
}
