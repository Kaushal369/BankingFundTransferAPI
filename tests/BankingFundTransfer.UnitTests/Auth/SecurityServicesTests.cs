using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Infrastructure.Security;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace BankingFundTransfer.UnitTests.Auth;

public class SecurityServicesTests
{
    private const string ValidSigningKey = "UnitTest_SuperSecret_SigningKey_AtLeast_32_Bytes_Long_2026!";

    [Fact]
    public void PasswordHasher_ShouldHashAndVerify_WithoutStoringPlaintext()
    {
        var sut = new PasswordHasherService();
        var customer = new Customer { PublicId = Guid.NewGuid(), Email = "user@example.com" };

        var hash1 = sut.HashPassword(customer, "Strong@Pass123");
        var hash2 = sut.HashPassword(customer, "Strong@Pass123");

        hash1.Should().NotBe("Strong@Pass123");
        hash1.Should().NotBe(hash2);
        sut.VerifyPassword(customer, hash1, "Strong@Pass123").Should().Be(PasswordVerifyResult.Success);
        sut.VerifyPassword(customer, hash1, "Wrong@Pass123").Should().Be(PasswordVerifyResult.Failed);
    }

    [Fact]
    public void RefreshTokenGenerator_ShouldGenerateUniqueTokens_AndDeterministicSha256Hash()
    {
        var sut = new RefreshTokenGenerator();

        var token1 = sut.GenerateToken();
        var token2 = sut.GenerateToken();
        var hash1a = sut.HashToken(token1);
        var hash1b = sut.HashToken(token1);

        token1.Should().NotBeNullOrWhiteSpace();
        token1.Should().NotBe(token2);
        hash1a.Should().HaveLength(64);
        hash1a.Should().Be(hash1b);
        hash1a.Should().NotBe(token1);
    }

    [Fact]
    public void JwtTokenService_ShouldGenerateValidTokenWithExpectedClaimsAndExpiration()
    {
        var nowUtc = new DateTime(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc);
        var clock = Substitute.For<IDateTimeProvider>();
        clock.UtcNow.Returns(nowUtc);

        var jwtOptions = Options.Create(new JwtOptions
        {
            Issuer = "BankingFundTransferAPI",
            Audience = "BankingFundTransferAPI.Clients",
            SigningKey = ValidSigningKey,
            AccessTokenExpiryMinutes = 15,
            RefreshTokenExpiryDays = 7
        });

        var sut = new JwtTokenService(jwtOptions, clock);
        var customer = new Customer
        {
            PublicId = Guid.NewGuid(),
            Role = BankingFundTransfer.Domain.Enums.CustomerRole.CUSTOMER
        };

        var (accessToken, expiresInSeconds, expiresAtUtc) = sut.GenerateAccessToken(customer);

        expiresInSeconds.Should().Be(900);
        expiresAtUtc.Should().Be(nowUtc.AddMinutes(15));

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var parsed = handler.ReadJwtToken(accessToken);

        parsed.Issuer.Should().Be("BankingFundTransferAPI");
        parsed.Audiences.Should().Contain("BankingFundTransferAPI.Clients");
        parsed.Claims.First(c => c.Type == JwtRegisteredClaimNames.Sub).Value.Should().Be(customer.PublicId.ToString("D"));
        parsed.Claims.First(c => c.Type == "role").Value.Should().Be("CUSTOMER");
        parsed.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Jti);

        var admin = new Customer
        {
            PublicId = Guid.NewGuid(),
            Role = BankingFundTransfer.Domain.Enums.CustomerRole.ADMIN
        };
        var (adminToken, _, _) = sut.GenerateAccessToken(admin);
        var parsedAdmin = handler.ReadJwtToken(adminToken);
        parsedAdmin.Claims.First(c => c.Type == "role").Value.Should().Be("ADMIN");

        var validationParams = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = "BankingFundTransferAPI",
            ValidateAudience = true,
            ValidAudience = "BankingFundTransferAPI.Clients",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ValidSigningKey)),
            ValidateLifetime = false
        };

        var principal = handler.ValidateToken(accessToken, validationParams, out _);
        principal.Identity!.IsAuthenticated.Should().BeTrue();
    }

    [Fact]
    public void JwtOptions_ShouldRejectShortSigningKey()
    {
        var options = new JwtOptions
        {
            Issuer = "BankingFundTransferAPI",
            Audience = "Clients",
            SigningKey = "too-short-key"
        };

        var results = new List<ValidationResult>();
        var isValid = Validator.TryValidateObject(options, new ValidationContext(options), results, true);

        isValid.Should().BeFalse();
        results.Should().Contain(r => r.ErrorMessage!.Contains("32 bytes"));
    }
}
