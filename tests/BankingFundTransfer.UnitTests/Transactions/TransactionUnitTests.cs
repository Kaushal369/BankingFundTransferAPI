using AutoMapper;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.DTOs.Transactions;
using BankingFundTransfer.Application.Mappings;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Application.Validators.Transactions;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace BankingFundTransfer.UnitTests.Transactions;

public class TransactionUnitTests
{
    private readonly IMapper _mapper;
    private readonly IAccountRepository _accountRepo = Substitute.For<IAccountRepository>();
    private readonly ITransactionReadRepository _txRepo = Substitute.For<ITransactionReadRepository>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();

    public TransactionUnitTests()
    {
        var config = new MapperConfiguration(cfg => cfg.AddProfile<TransactionMappingProfile>());
        config.AssertConfigurationIsValid();
        _mapper = config.CreateMapper();
    }

    private TransactionService CreateSut() => new(
        _accountRepo,
        _txRepo,
        _currentUser,
        _mapper,
        new TransactionHistoryQueryValidator());

    [Fact]
    public void MappingProfile_ShouldMaskCounterpartyAndHandleOpeningBalanceNullCounterparty()
    {
        var transfer = new TransactionReadProjection(
            Guid.NewGuid(), "TXN-1", TransactionType.TRANSFER, TransactionStatus.COMPLETED,
            "DEBIT", 500m, "INR", "Rent", "Priya Nair", "1000200030004567",
            1000m, 500m, null, DateTime.UtcNow, DateTime.UtcNow);

        var mappedTransfer = _mapper.Map<TransactionHistoryItemResponse>(transfer);
        mappedTransfer.CounterpartyMaskedAccountNumber.Should().Be("****4567");
        mappedTransfer.CounterpartyName.Should().Be("Priya Nair");
        mappedTransfer.Direction.Should().Be("DEBIT");

        var opening = transfer with
        {
            TransactionType = TransactionType.OPENING_BALANCE,
            Direction = "CREDIT",
            CounterpartyName = null,
            CounterpartyAccountNumber = null
        };
        var mappedOpening = _mapper.Map<TransactionDetailsResponse>(opening);
        mappedOpening.CounterpartyMaskedAccountNumber.Should().BeNull();
        mappedOpening.CounterpartyName.Should().BeNull();
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public void Validator_ShouldRejectInvalidPagination(int pageNumber, int pageSize)
    {
        var validator = new TransactionHistoryQueryValidator();
        var result = validator.Validate(new TransactionHistoryQuery(pageNumber, pageSize));
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validator_ShouldRejectInvalidDateRangeAndEnums()
    {
        var validator = new TransactionHistoryQueryValidator();

        var badDates = validator.Validate(new TransactionHistoryQuery(
            StartDate: new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc),
            EndDate: new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc)));
        badDates.IsValid.Should().BeFalse();

        var badType = validator.Validate(new TransactionHistoryQuery(TransactionType: "WIRE"));
        badType.IsValid.Should().BeFalse();

        var badStatus = validator.Validate(new TransactionHistoryQuery(Status: "UNKNOWN"));
        badStatus.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task GetAccountTransactions_ShouldComputePaginationMetadataCorrectly()
    {
        var customerId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(customerId);
        _accountRepo.GetOwnedByPublicIdAsNoTrackingAsync(customerId, accountId, Arg.Any<CancellationToken>())
            .Returns(new Account { Id = 10, PublicId = accountId });

        var sample = new TransactionReadProjection(
            Guid.NewGuid(), "TXN-1", TransactionType.TRANSFER, TransactionStatus.COMPLETED,
            "DEBIT", 100m, "INR", null, "Priya", "1000000000001002", 500m, 400m, null,
            DateTime.UtcNow, DateTime.UtcNow);

        _txRepo.GetAccountTransactionsAsNoTrackingAsync(Arg.Any<TransactionHistoryFilter>(), Arg.Any<CancellationToken>())
            .Returns((new List<TransactionReadProjection> { sample }, 45));

        var sut = CreateSut();
        var page2 = await sut.GetAccountTransactionsAsync(accountId, new TransactionHistoryQuery(PageNumber: 2, PageSize: 20));

        page2.IsSuccess.Should().BeTrue();
        page2.Value!.PageNumber.Should().Be(2);
        page2.Value.PageSize.Should().Be(20);
        page2.Value.TotalCount.Should().Be(45);
        page2.Value.TotalPages.Should().Be(3);
        page2.Value.HasPreviousPage.Should().BeTrue();
        page2.Value.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public async Task GetAccountTransactions_EmptyAndUnowned_ShouldBehaveCorrectly()
    {
        var customerId = Guid.NewGuid();
        var ownedId = Guid.NewGuid();
        var unownedId = Guid.NewGuid();

        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(customerId);
        _accountRepo.GetOwnedByPublicIdAsNoTrackingAsync(customerId, ownedId, Arg.Any<CancellationToken>())
            .Returns(new Account { Id = 10, PublicId = ownedId });
        _txRepo.GetAccountTransactionsAsNoTrackingAsync(Arg.Any<TransactionHistoryFilter>(), Arg.Any<CancellationToken>())
            .Returns((Array.Empty<TransactionReadProjection>(), 0));

        var sut = CreateSut();

        var empty = await sut.GetAccountTransactionsAsync(ownedId, new TransactionHistoryQuery());
        empty.IsSuccess.Should().BeTrue();
        empty.Value!.Items.Should().BeEmpty();
        empty.Value.TotalCount.Should().Be(0);
        empty.Value.TotalPages.Should().Be(0);
        empty.Value.HasPreviousPage.Should().BeFalse();
        empty.Value.HasNextPage.Should().BeFalse();

        var unowned = await sut.GetAccountTransactionsAsync(unownedId, new TransactionHistoryQuery());
        unowned.IsSuccess.Should().BeFalse();
        unowned.Error!.StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task GetTransactionDetails_MissingOrUnauthorized_ShouldReturn404()
    {
        var customerId = Guid.NewGuid();
        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(customerId);

        var sut = CreateSut();
        var result = await sut.GetTransactionDetailsAsync(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
        result.Error!.StatusCode.Should().Be(404);
    }
}
