using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Auth;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Application.Validators.Auth;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Infrastructure.Security;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace BankingFundTransfer.UnitTests.Auth;

public class AuthServiceTests
{
    private readonly ICustomerRepository _customerRepo = Substitute.For<ICustomerRepository>();
    private readonly IAccountRepository _accountRepo = Substitute.For<IAccountRepository>();
    private readonly IRefreshTokenRepository _refreshRepo = Substitute.For<IRefreshTokenRepository>();
    private readonly IAuditLogRepository _auditRepo = Substitute.For<IAuditLogRepository>();
    private readonly IUnitOfWork _uow = Substitute.For<IUnitOfWork>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IDateTimeProvider _clock = Substitute.For<IDateTimeProvider>();
    private readonly PasswordHasherService _passwordHasher = new();
    private readonly RefreshTokenGenerator _refreshGenerator = new();
    private readonly DateTime _nowUtc = new(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc);

    private readonly List<AuditLog> _capturedAudits = new();
    private readonly List<RefreshToken> _capturedRefreshTokens = new();
    private Customer? _capturedCustomer;
    private Account? _capturedAccount;

    public AuthServiceTests()
    {
        _clock.UtcNow.Returns(_nowUtc);
        _currentUser.IpAddress.Returns("127.0.0.1");
        _currentUser.UserAgent.Returns("xUnit");
        _currentUser.CorrelationId.Returns("corr-123");

        _uow.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                var action = callInfo.ArgAt<Func<CancellationToken, Task>>(0);
                await action(CancellationToken.None);
            });

        _customerRepo.AddAsync(Arg.Do<Customer>(c =>
        {
            c.Id = 42;
            _capturedCustomer = c;
        }), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        _accountRepo.AddAsync(Arg.Do<Account>(a =>
        {
            a.Id = 100;
            _capturedAccount = a;
        }), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        _refreshRepo.AddAsync(Arg.Do<RefreshToken>(t => _capturedRefreshTokens.Add(t)), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        _auditRepo.AddAsync(Arg.Do<AuditLog>(a => _capturedAudits.Add(a)), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
    }

    private AuthService CreateSut()
    {
        var jwtOptions = Options.Create(new JwtOptions
        {
            Issuer = "BankingFundTransferAPI",
            Audience = "BankingFundTransferAPI.Clients",
            SigningKey = "UnitTest_SuperSecret_SigningKey_AtLeast_32_Bytes_Long_2026!",
            AccessTokenExpiryMinutes = 15,
            RefreshTokenExpiryDays = 7
        });

        var jwtService = new JwtTokenService(jwtOptions, _clock);

        return new AuthService(
            _customerRepo,
            _accountRepo,
            _refreshRepo,
            _auditRepo,
            _uow,
            _passwordHasher,
            jwtService,
            _refreshGenerator,
            _clock,
            _currentUser,
            Options.Create(new CurrencyOptions { DefaultCurrency = "INR" }),
            Options.Create(new TransferLimitOptions
            {
                MinTransferAmount = 1m,
                MaxSingleTransferAmount = 100000m,
                DefaultDailyTransferLimitAmount = 200000m,
                BusinessTimeZoneId = "Asia/Kolkata"
            }),
            jwtOptions,
            new RegisterRequestValidator(),
            new LoginRequestValidator(),
            new RefreshTokenRequestValidator(),
            new LogoutRequestValidator());
    }

    [Fact]
    public async Task RegisterAsync_ShouldCreateCustomerDefaultZeroAccountAndAuditLogs()
    {
        var sut = CreateSut();
        var request = new RegisterRequest("Aarav Sharma", "AARAV@Example.com", "+919876543210", "Strong@Pass123");

        var result = await sut.RegisterAsync(request);

        result.IsSuccess.Should().BeTrue();
        _capturedCustomer.Should().NotBeNull();
        _capturedCustomer!.Email.Should().Be("aarav@example.com");
        _capturedCustomer.PasswordHash.Should().NotBe("Strong@Pass123");

        _capturedAccount.Should().NotBeNull();
        _capturedAccount!.CustomerId.Should().Be(42);
        _capturedAccount.AccountType.Should().Be(AccountType.SAVINGS);
        _capturedAccount.Currency.Should().Be("INR");
        _capturedAccount.AvailableBalance.Should().Be(0.00m);
        _capturedAccount.Status.Should().Be(AccountStatus.ACTIVE);

        _capturedAudits.Select(a => a.EventType).Should().Contain(new[] { "CUSTOMER_REGISTERED", "ACCOUNT_CREATED" });
        result.Value!.DefaultAccount.MaskedAccountNumber.Should().StartWith("****");
    }

    [Fact]
    public async Task RegisterAsync_ShouldRejectDuplicateEmailWith409()
    {
        _customerRepo.ExistsByEmailAsync("aarav@example.com", Arg.Any<CancellationToken>()).Returns(true);
        var sut = CreateSut();

        var result = await sut.RegisterAsync(new RegisterRequest("Aarav", "aarav@example.com", "+919876543210", "Strong@Pass123"));

        result.IsSuccess.Should().BeFalse();
        result.Error!.StatusCode.Should().Be(409);
        result.Error.ErrorCode.Should().Be("EMAIL_ALREADY_REGISTERED");
    }

    [Fact]
    public async Task LoginAsync_ShouldStoreOnlyHashedRefreshToken_AndWriteAudit()
    {
        var customer = new Customer { Id = 1, PublicId = Guid.NewGuid(), Email = "a@b.com", Status = CustomerStatus.ACTIVE };
        customer.PasswordHash = _passwordHasher.HashPassword(customer, "Strong@Pass123");
        _customerRepo.GetByEmailAsync("a@b.com", Arg.Any<CancellationToken>()).Returns(customer);

        var sut = CreateSut();
        var result = await sut.LoginAsync(new LoginRequest("a@b.com", "Strong@Pass123"));

        result.IsSuccess.Should().BeTrue();
        _capturedRefreshTokens.Should().HaveCount(1);
        _capturedRefreshTokens[0].TokenHash.Should().NotBe(result.Value!.RefreshToken);
        _capturedRefreshTokens[0].TokenHash.Should().Be(_refreshGenerator.HashToken(result.Value.RefreshToken));
        _capturedAudits.Should().Contain(a => a.EventType == "LOGIN_SUCCEEDED" && a.Outcome == AuditOutcome.SUCCESS);
    }

    [Fact]
    public async Task LoginAsync_ShouldReturn401AndAuditOnWrongPassword()
    {
        var customer = new Customer { Id = 1, PublicId = Guid.NewGuid(), Email = "a@b.com", Status = CustomerStatus.ACTIVE };
        customer.PasswordHash = _passwordHasher.HashPassword(customer, "Strong@Pass123");
        _customerRepo.GetByEmailAsync("a@b.com", Arg.Any<CancellationToken>()).Returns(customer);

        var sut = CreateSut();
        var result = await sut.LoginAsync(new LoginRequest("a@b.com", "Wrong@Pass123"));

        result.IsSuccess.Should().BeFalse();
        result.Error!.StatusCode.Should().Be(401);
        _capturedAudits.Should().Contain(a => a.EventType == "LOGIN_FAILED" && a.Outcome == AuditOutcome.FAILURE);
        _capturedAudits.Should().OnlyContain(a => !a.Metadata!.Contains("Wrong@Pass123"));
    }

    [Fact]
    public async Task RefreshTokenAsync_ShouldRotateTokenAndKeepSameFamily()
    {
        var customer = new Customer { Id = 1, PublicId = Guid.NewGuid(), Status = CustomerStatus.ACTIVE };
        var familyId = Guid.NewGuid();
        var rawOld = _refreshGenerator.GenerateToken();
        var oldHash = _refreshGenerator.HashToken(rawOld);

        var existing = new RefreshToken
        {
            Id = 10,
            CustomerId = 1,
            Customer = customer,
            TokenFamilyId = familyId,
            TokenHash = oldHash,
            ExpiresAtUtc = _nowUtc.AddDays(5),
            CreatedAtUtc = _nowUtc.AddDays(-2)
        };

        _refreshRepo.GetByHashWithCustomerAsync(oldHash, Arg.Any<CancellationToken>()).Returns(existing);

        var sut = CreateSut();
        var result = await sut.RefreshTokenAsync(new RefreshTokenRequest(rawOld));

        result.IsSuccess.Should().BeTrue();
        existing.RevokedAtUtc.Should().Be(_nowUtc);
        existing.ReplacedByTokenHash.Should().Be(_refreshGenerator.HashToken(result.Value!.RefreshToken));
        _capturedRefreshTokens.Should().HaveCount(1);
        _capturedRefreshTokens[0].TokenFamilyId.Should().Be(familyId);
        _capturedAudits.Should().Contain(a => a.EventType == "REFRESH_TOKEN_ROTATED");
    }

    [Fact]
    public async Task RefreshTokenAsync_OnRevokedTokenReuse_ShouldRevokeEntireFamilyAndAudit()
    {
        var customer = new Customer { Id = 1, PublicId = Guid.NewGuid(), Status = CustomerStatus.ACTIVE };
        var familyId = Guid.NewGuid();
        var rawReused = _refreshGenerator.GenerateToken();
        var reusedHash = _refreshGenerator.HashToken(rawReused);

        var revokedToken = new RefreshToken
        {
            Id = 10,
            CustomerId = 1,
            Customer = customer,
            TokenFamilyId = familyId,
            TokenHash = reusedHash,
            RevokedAtUtc = _nowUtc.AddMinutes(-10),
            ExpiresAtUtc = _nowUtc.AddDays(5)
        };

        var activeSibling = new RefreshToken
        {
            Id = 11,
            CustomerId = 1,
            Customer = customer,
            TokenFamilyId = familyId,
            TokenHash = "active-sibling-hash",
            ExpiresAtUtc = _nowUtc.AddDays(7)
        };

        _refreshRepo.GetByHashWithCustomerAsync(reusedHash, Arg.Any<CancellationToken>()).Returns(revokedToken);
        _refreshRepo.GetActiveByFamilyAsync(familyId, Arg.Any<CancellationToken>())
            .Returns(new List<RefreshToken> { activeSibling });

        var sut = CreateSut();
        var result = await sut.RefreshTokenAsync(new RefreshTokenRequest(rawReused));

        result.IsSuccess.Should().BeFalse();
        result.Error!.StatusCode.Should().Be(401);
        result.Error.ErrorCode.Should().Be("REFRESH_TOKEN_REVOKED");
        activeSibling.RevokedAtUtc.Should().Be(_nowUtc);
        _capturedAudits.Should().Contain(a => a.EventType == "REFRESH_TOKEN_REUSE_DETECTED" && a.Outcome == AuditOutcome.FAILURE);
    }

    [Fact]
    public async Task LogoutAsync_ShouldRevokeTokenAndRejectCrossCustomerRevocation()
    {
        var owner = new Customer { Id = 1, PublicId = Guid.NewGuid(), Status = CustomerStatus.ACTIVE };
        var otherCustomerId = Guid.NewGuid();
        var rawToken = _refreshGenerator.GenerateToken();
        var tokenHash = _refreshGenerator.HashToken(rawToken);
        var tokenEntity = new RefreshToken
        {
            Id = 5,
            CustomerId = 1,
            Customer = owner,
            TokenFamilyId = Guid.NewGuid(),
            TokenHash = tokenHash,
            ExpiresAtUtc = _nowUtc.AddDays(7)
        };

        _refreshRepo.GetByHashWithCustomerAsync(tokenHash, Arg.Any<CancellationToken>()).Returns(tokenEntity);

        // Cross-customer attempt must fail with 403.
        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(otherCustomerId);

        var sut = CreateSut();
        var forbidden = await sut.LogoutAsync(new LogoutRequest(rawToken));
        forbidden.IsSuccess.Should().BeFalse();
        forbidden.Error!.StatusCode.Should().Be(403);
        tokenEntity.RevokedAtUtc.Should().BeNull();

        // Owner attempt succeeds and revokes token.
        _currentUser.CustomerPublicId.Returns(owner.PublicId);
        var ok = await sut.LogoutAsync(new LogoutRequest(rawToken));
        ok.IsSuccess.Should().BeTrue();
        tokenEntity.RevokedAtUtc.Should().Be(_nowUtc);
        _capturedAudits.Should().Contain(a => a.EventType == "LOGOUT");
    }
}
