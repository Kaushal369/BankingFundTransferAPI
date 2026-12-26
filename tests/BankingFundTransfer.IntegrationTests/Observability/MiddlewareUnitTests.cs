using System.Text.Json;
using BankingFundTransfer.API.Extensions;
using BankingFundTransfer.API.Middleware;
using BankingFundTransfer.Domain.Exceptions;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BankingFundTransfer.IntegrationTests.Observability;

public class MiddlewareUnitTests
{
    [Fact]
    public void CorrelationId_ShouldPreserveValid_AndRejectMalformedOrTooLong()
    {
        CorrelationIdMiddleware.ResolveCorrelationId("req-abc_123.45").Should().Be("req-abc_123.45");

        var generatedWhenMissing = CorrelationIdMiddleware.ResolveCorrelationId(null);
        Guid.TryParse(generatedWhenMissing, out _).Should().BeTrue();

        var generatedWhenTooLong = CorrelationIdMiddleware.ResolveCorrelationId(new string('a', 65));
        generatedWhenTooLong.Should().NotBe(new string('a', 65));
        Guid.TryParse(generatedWhenTooLong, out _).Should().BeTrue();

        var generatedWhenMalformed = CorrelationIdMiddleware.ResolveCorrelationId("bad\r\nheader value");
        generatedWhenMalformed.Should().NotContain("\r");
        Guid.TryParse(generatedWhenMalformed, out _).Should().BeTrue();
    }

    [Fact]
    public async Task GlobalExceptionMiddleware_ShouldReturnProblemDetailsWithoutLeakingInternalDetails()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Items[CorrelationIdMiddleware.ItemKey] = "corr-err-1";

        var sut = new GlobalExceptionMiddleware(
            _ => throw new InvalidOperationException("SECRET_SQL_SERVER_PASSWORD_DETAIL"),
            NullLogger<GlobalExceptionMiddleware>.Instance);

        await sut.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        context.Response.ContentType.Should().Be("application/problem+json");
        context.Response.Headers[CorrelationIdMiddleware.HeaderName].ToString().Should().Be("corr-err-1");

        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        body.Should().NotContain("SECRET_SQL_SERVER_PASSWORD_DETAIL");
        body.Should().NotContain("InvalidOperationException");

        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("errorCode").GetString().Should().Be("INTERNAL_SERVER_ERROR");
        doc.RootElement.GetProperty("correlationId").GetString().Should().Be("corr-err-1");
        doc.RootElement.GetProperty("detail").GetString().Should().Be("An unexpected error occurred.");
    }

    [Fact]
    public async Task GlobalExceptionMiddleware_ShouldMapDomainExceptionTo422ProblemDetails()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Items[CorrelationIdMiddleware.ItemKey] = "corr-dom-1";

        var sut = new GlobalExceptionMiddleware(
            _ => throw new DomainException("LEDGER_ENTRY_COUNT_MISMATCH", "Expected exactly 2 entries."),
            NullLogger<GlobalExceptionMiddleware>.Instance);

        await sut.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("errorCode").GetString().Should().Be("LEDGER_ENTRY_COUNT_MISMATCH");
    }

    [Theory]
    [InlineData("password", "MySecret@123")]
    [InlineData("PasswordHash", "AQAAAA...")]
    [InlineData("Authorization", "Bearer eyJhbGci...")]
    [InlineData("accessToken", "eyJ...")]
    [InlineData("refreshToken", "opaque-secret")]
    [InlineData("signingKey", "super-secret-key")]
    [InlineData("connectionString", "Server=x;Password=y")]
    public void SensitiveDataRedactor_ShouldRedactSensitiveKeys(string key, string value)
    {
        SensitiveDataRedactor.RedactValue(key, value).Should().Be("[REDACTED]");
    }

    [Fact]
    public void SensitiveDataRedactor_ShouldPreserveNonSensitiveKeys()
    {
        SensitiveDataRedactor.RedactValue("correlationId", "corr-123").Should().Be("corr-123");
    }
}
