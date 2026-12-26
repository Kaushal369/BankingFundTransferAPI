using AutoMapper;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Accounts;
using BankingFundTransfer.Application.Mappings;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Application.Validators.Accounts;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Infrastructure.Time;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace BankingFundTransfer.UnitTests.Customers;

public class CustomerAccountTests
{
    private readonly IMapper _mapper;
    private readonly ICustomerRepository _customerRepo = Substitute.For<ICustomerRepository>();
    private readonly IAccountRepository _accountRepo = Substitute.For<IAccountRepository>();
    private readonly IDailyTransferLimitRepository _limitRepo = Substitute.For<IDailyTransferLimitRepository>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IDateTimeProvider _clock = Substitute.For<IDateTimeProvider>();

    public CustomerAccountTests()
    {
        var config = new MapperConfiguration(cfg => cfg.AddProfile<CustomerAccountMappingProfile>());
        config.AssertConfigurationIsValid();
        _mapper = config.CreateMapper();
    }

    [Fact]
    public void AutoMapperProfile_ShouldBeValid_AndMaskAccountNumbers()
    {
        var account = new Account
        {
            Id = 1,
            PublicId = Guid.NewGuid(),
            AccountNumber = "1000200030004567",
            AccountType = AccountType.SAVINGS,
            Currency = "INR",
            AvailableBalance = 12345.67m,
            Status = AccountStatus.DEBIT_FROZEN
        };

        var summary = _mapper.Map<AccountSummaryResponse>(account);

        summary.AccountId.Should().Be(account.PublicId);
        summary.MaskedAccountNumber.Should().Be("****4567");
        summary.Status.Should().Be("DEBIT_FROZEN");
    }

    [Fact]
    public void SystemDateTimeProvider_ShouldUseAsiaKolkataMidnightBoundary()
    {
        var provider = new SystemDateTimeProvider(
            Options.Create(new TransferLimitOptions { BusinessTimeZoneId = "Asia/Kolkata" }));

        // 18:29:59 UTC == 23:59:59 IST (same day)
        var beforeMidnightIst = new DateTime(2026, 12, 26, 18, 29, 59, DateTimeKind.Utc);
        provider.ToBusinessDate(beforeMidnightIst).Should().Be(new DateOnly(2026, 12, 26));

        // 18:30:00 UTC == 00:00:00 IST (next day)
        var atMidnightIst = new DateTime(2026, 12, 26, 18, 30, 0, DateTimeKind.Utc);
        provider.ToBusinessDate(atMidnightIst).Should().Be(new DateOnly(2026, 12, 27));
        provider.GetNextBusinessDayResetUtc(beforeMidnightIst).Should().Be(atMidnightIst);
    }

    [Fact]
    public async Task CustomerService_ShouldReturnProfileForActiveCustomer()
    {
        var publicId = Guid.NewGuid();
        var customer = new Customer
        {
            Id = 10,
            PublicId = publicId,
            FullName = "Aarav Sharma",
            Email = "aarav@example.com",
            PhoneNumber = "+919800000001",
            PasswordHash = "secret-hash-must-not-leak",
            Status = CustomerStatus.ACTIVE,
            CreatedAtUtc = new DateTime(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc)
        };

        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(publicId);
        _customerRepo.GetByPublicIdAsNoTrackingAsync(publicId, Arg.Any<CancellationToken>()).Returns(customer);

        var sut = new CustomerService(_customerRepo, _currentUser, _mapper);
        var result = await sut.GetCurrentCustomerProfileAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.CustomerId.Should().Be(publicId);
        result.Value.Email.Should().Be("aarav@example.com");
    }

    [Fact]
    public async Task AccountService_ShouldComputeIstDailyRemaining_AndReturn404ForUnownedAccount()
    {
        var customerId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var nowUtc = new DateTime(2026, 12, 26, 19, 0, 0, DateTimeKind.Utc); // 2026-12-27 00:30 IST
        var istDate = new DateOnly(2026, 12, 27);
        var resetUtc = new DateTime(2026, 12, 27, 18, 30, 0, DateTimeKind.Utc);

        var account = new Account
        {
            Id = 77,
            PublicId = accountId,
            AccountNumber = "1000200030009999",
            AccountType = AccountType.SAVINGS,
            Currency = "INR",
            AvailableBalance = 75000.00m,
            DailyTransferLimitAmount = 200000.00m,
            Status = AccountStatus.ACTIVE
        };

        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(customerId);
        _clock.UtcNow.Returns(nowUtc);
        _clock.ToBusinessDate(nowUtc).Returns(istDate);
        _clock.GetNextBusinessDayResetUtc(nowUtc).Returns(resetUtc);
        _accountRepo.GetOwnedByPublicIdAsNoTrackingAsync(customerId, accountId, Arg.Any<CancellationToken>())
            .Returns(account);
        _limitRepo.GetUsedAmountAsNoTrackingAsync(77, istDate, Arg.Any<CancellationToken>())
            .Returns(45000.00m);

        var sut = new AccountService(
            _accountRepo,
            _limitRepo,
            _currentUser,
            _clock,
            _mapper,
            new AccountListQueryValidator());

        var balance = await sut.GetAccountBalanceAsync(accountId);
        balance.IsSuccess.Should().BeTrue();
        balance.Value!.AvailableBalance.Should().Be(75000.00m);
        balance.Value.DailyUsedAmount.Should().Be(45000.00m);
        balance.Value.DailyRemainingAmount.Should().Be(155000.00m);
        balance.Value.BusinessDateIst.Should().Be(istDate);
        balance.Value.LimitResetsAtUtc.Should().Be(resetUtc);

        // Missing or unowned account -> 404
        var missingId = Guid.NewGuid();
        var notFound = await sut.GetAccountDetailsAsync(missingId);
        notFound.IsSuccess.Should().BeFalse();
        notFound.Error!.StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task AccountService_ShouldRejectInvalidStatusFilterWith400()
    {
        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(Guid.NewGuid());

        var sut = new AccountService(
            _accountRepo,
            _limitRepo,
            _currentUser,
            _clock,
            _mapper,
            new AccountListQueryValidator());

        var result = await sut.GetAccountsAsync(new AccountListQuery("NOT_A_STATUS"));

        result.IsSuccess.Should().BeFalse();
        result.Error!.StatusCode.Should().Be(400);
    }
}
