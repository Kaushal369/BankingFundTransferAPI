using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Deposits;
using BankingFundTransfer.Application.DTOs.Transfers;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Application.Validators.Deposits;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Domain.Exceptions;
using BankingFundTransfer.Domain.Helpers;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace BankingFundTransfer.UnitTests.Deposits;

public class DepositUnitTests
{
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly ICustomerRepository _customerRepo = Substitute.For<ICustomerRepository>();
    private readonly IDepositExecutor _executor = Substitute.For<IDepositExecutor>();
    private readonly IDateTimeProvider _clock = Substitute.For<IDateTimeProvider>();
    private readonly IOptions<DepositLimitOptions> _limitOptions = Options.Create(new DepositLimitOptions
    {
        MinDepositAmount = 1.00m,
        MaxSingleDepositAmount = 1000000.00m
    });

    private DepositService CreateSut() => new(
        _currentUser,
        _customerRepo,
        _executor,
        _clock,
        new InitiateDepositRequestValidator(_limitOptions));

    [Fact]
    public void RequestHasher_ShouldBeDeterministicDomainPrefixedAndSensitiveToChanges()
    {
        var req1 = new InitiateDepositRequest(" 1000000000001001 ", 500.0m, "inr", "bank_transfer", " ref-001 ", " Cash desk ");
        var req2 = new InitiateDepositRequest("1000000000001001", 500.00m, "INR", "BANK_TRANSFER", "REF-001", "Cash desk");
        var reqDiffChannel = new InitiateDepositRequest("1000000000001001", 500.00m, "INR", "WIRE", "REF-001", "Cash desk");
        var reqDiffRef = new InitiateDepositRequest("1000000000001001", 500.00m, "INR", "BANK_TRANSFER", "REF-002", "Cash desk");

        DepositRequestHasher.ComputeCanonicalHash(req1)
            .Should().Be(DepositRequestHasher.ComputeCanonicalHash(req2));
        DepositRequestHasher.ComputeCanonicalHash(req1)
            .Should().NotBe(DepositRequestHasher.ComputeCanonicalHash(reqDiffChannel));
        DepositRequestHasher.ComputeCanonicalHash(req1)
            .Should().NotBe(DepositRequestHasher.ComputeCanonicalHash(reqDiffRef));

        // Domain-separated from transfer request hashes
        var transferHash = TransferRequestHasher.ComputeCanonicalHash(
            new InitiateTransferRequest("1000000000001001", 500.00m, "INR", "Cash desk"));
        DepositRequestHasher.ComputeCanonicalHash(req1).Should().NotBe(transferHash);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    [InlineData(0.99)]
    [InlineData(1000000.01)]
    [InlineData(100.123)]
    public void Validator_ShouldRejectInvalidDepositAmounts(decimal amount)
    {
        var validator = new InitiateDepositRequestValidator(_limitOptions);
        var result = validator.Validate(
            new InitiateDepositRequest("1000000000001001", amount, "INR", "CASH", "EXT-001"));
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("", "EXT-1", "INR")]
    [InlineData("UNKNOWN_CHANNEL", "EXT-1", "INR")]
    [InlineData("CASH", "", "INR")]
    [InlineData("CASH", "BAD REF WITH SPACES", "INR")]
    [InlineData("CASH", "EXT-1", "IN")]
    public void Validator_ShouldRejectInvalidChannelReferenceOrCurrency(string channel, string externalRef, string currency)
    {
        var validator = new InitiateDepositRequestValidator(_limitOptions);
        var result = validator.Validate(
            new InitiateDepositRequest("1000000000001001", 100.00m, currency, channel, externalRef));
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validator_ShouldAcceptValidDepositAndAllSupportedChannels()
    {
        var validator = new InitiateDepositRequestValidator(_limitOptions);
        foreach (var channel in Enum.GetNames<DepositChannel>())
        {
            var result = validator.Validate(
                new InitiateDepositRequest("1000000000001001", 1000000.00m, "INR", channel, "WIRE:2026/001-A", "Valid deposit"));
            result.IsValid.Should().BeTrue($"channel {channel} should be valid");
        }
    }

    [Theory]
    [InlineData(AccountStatus.PENDING_ACTIVATION, false)]
    [InlineData(AccountStatus.ACTIVE, true)]
    [InlineData(AccountStatus.DEBIT_FROZEN, true)]
    [InlineData(AccountStatus.FULL_FROZEN, false)]
    [InlineData(AccountStatus.CLOSED, false)]
    public void AccountDepositStatusRules_ShouldEnforceConfirmedPolicy(AccountStatus status, bool expectedCanReceive)
    {
        var account = new Account { Status = status };
        account.CanReceiveDeposit().Should().Be(expectedCanReceive);
    }

    [Fact]
    public void LedgerInvariantChecker_EnsureValidDeposit_ShouldValidateSingleCreditAndRejectInvalidSets()
    {
        var tx = new Transaction
        {
            Id = 5,
            TransactionType = TransactionType.DEPOSIT,
            Status = TransactionStatus.COMPLETED,
            SourceAccountId = null,
            DestinationAccountId = 20,
            Amount = 750.00m,
            Currency = "INR",
            DepositChannel = DepositChannel.WIRE,
            ExternalReference = "WIRE-2026-001",
            InitiatedByCustomerId = 1
        };

        var credit = new TransactionEntry
        {
            TransactionId = 5,
            AccountId = 20,
            EntryType = EntryType.CREDIT,
            Amount = 750.00m,
            Currency = "INR",
            BalanceBefore = 250.00m,
            BalanceAfter = 1000.00m
        };

        var validAct = () => LedgerInvariantChecker.EnsureValidDeposit(tx, new[] { credit });
        validAct.Should().NotThrow();

        // Wrong entry count
        var twoEntries = () => LedgerInvariantChecker.EnsureValidDeposit(tx, new[] { credit, credit });
        twoEntries.Should().Throw<DomainException>().Where(e => e.ErrorCode == "LEDGER_ENTRY_COUNT_MISMATCH");

        // DEBIT entry rejected
        var debit = new TransactionEntry
        {
            TransactionId = 5,
            AccountId = 20,
            EntryType = EntryType.DEBIT,
            Amount = 750.00m,
            Currency = "INR",
            BalanceBefore = 1000.00m,
            BalanceAfter = 250.00m
        };
        var debitAct = () => LedgerInvariantChecker.EnsureValidDeposit(tx, new[] { debit });
        debitAct.Should().Throw<DomainException>().Where(e => e.ErrorCode == "LEDGER_ENTRY_TYPE_INVALID");

        // Non-null SourceAccountId rejected
        var badSourceTx = new Transaction
        {
            Id = 5,
            TransactionType = TransactionType.DEPOSIT,
            Status = TransactionStatus.COMPLETED,
            SourceAccountId = 10,
            DestinationAccountId = 20,
            Amount = 750.00m,
            Currency = "INR",
            DepositChannel = DepositChannel.WIRE,
            ExternalReference = "WIRE-2026-001",
            InitiatedByCustomerId = 1
        };
        var badSourceAct = () => LedgerInvariantChecker.EnsureValidDeposit(badSourceTx, new[] { credit });
        badSourceAct.Should().Throw<DomainException>().Where(e => e.ErrorCode == "LEDGER_INVALID_ACCOUNTS");

        // Missing ExternalReference rejected
        var missingRefTx = new Transaction
        {
            Id = 5,
            TransactionType = TransactionType.DEPOSIT,
            Status = TransactionStatus.COMPLETED,
            SourceAccountId = null,
            DestinationAccountId = 20,
            Amount = 750.00m,
            Currency = "INR",
            DepositChannel = DepositChannel.WIRE,
            ExternalReference = null,
            InitiatedByCustomerId = 1
        };
        var missingRefAct = () => LedgerInvariantChecker.EnsureValidDeposit(missingRefTx, new[] { credit });
        missingRefAct.Should().Throw<DomainException>().Where(e => e.ErrorCode == "LEDGER_EXTERNAL_REFERENCE_MISSING");

        // Bad balance math rejected
        var badCredit = new TransactionEntry
        {
            TransactionId = 5,
            AccountId = 20,
            EntryType = EntryType.CREDIT,
            Amount = 750.00m,
            Currency = "INR",
            BalanceBefore = 250.00m,
            BalanceAfter = 999.99m
        };
        var badMathAct = () => LedgerInvariantChecker.EnsureValidDeposit(tx, new[] { badCredit });
        badMathAct.Should().Throw<DomainException>().Where(e => e.ErrorCode == "LEDGER_CREDIT_MATH_INVALID");
    }

    [Fact]
    public async Task DepositService_PreTx1AuthRoleAndValidationErrors_ShouldNeverClaimIdempotency()
    {
        var sut = CreateSut();
        var validReq = new InitiateDepositRequest("1000000000001001", 100m, "INR", "CASH", "REF-100");

        // 401 unauthenticated
        _currentUser.IsAuthenticated.Returns(false);
        var unauth = await sut.InitiateDepositAsync("k-1", validReq);
        unauth.IsSuccess.Should().BeFalse();
        unauth.Error!.StatusCode.Should().Be(401);

        // 403 customer role claim
        var userId = Guid.NewGuid();
        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(userId);
        _currentUser.Role.Returns("CUSTOMER");
        var forbidden = await sut.InitiateDepositAsync("k-2", validReq);
        forbidden.IsSuccess.Should().BeFalse();
        forbidden.Error!.StatusCode.Should().Be(403);

        // 400 missing Idempotency-Key
        _currentUser.Role.Returns("ADMIN");
        var missingKey = await sut.InitiateDepositAsync("   ", validReq);
        missingKey.IsSuccess.Should().BeFalse();
        missingKey.Error!.StatusCode.Should().Be(400);

        // 400 invalid payload
        var badReq = validReq with { Amount = 0m };
        var invalid = await sut.InitiateDepositAsync("k-3", badReq);
        invalid.IsSuccess.Should().BeFalse();
        invalid.Error!.StatusCode.Should().Be(400);

        // 403 demoted admin in DB even when JWT still carries ADMIN role
        _customerRepo.GetByPublicIdAsNoTrackingAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new Customer { Id = 5, PublicId = userId, Role = CustomerRole.CUSTOMER, Status = CustomerStatus.ACTIVE });
        var demoted = await sut.InitiateDepositAsync("k-4", validReq);
        demoted.IsSuccess.Should().BeFalse();
        demoted.Error!.StatusCode.Should().Be(403);

        // 403 inactive admin in DB
        _customerRepo.GetByPublicIdAsNoTrackingAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new Customer { Id = 5, PublicId = userId, Role = CustomerRole.ADMIN, Status = CustomerStatus.SUSPENDED });
        var inactive = await sut.InitiateDepositAsync("k-5", validReq);
        inactive.IsSuccess.Should().BeFalse();
        inactive.Error!.StatusCode.Should().Be(403);

        await _executor.DidNotReceiveWithAnyArgs().ClaimIdempotencyAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task DepositService_ShouldHandleReplayHashMismatchInProgressAndClaimedPaths()
    {
        var adminPublicId = Guid.NewGuid();
        var admin = new Customer { Id = 9, PublicId = adminPublicId, Role = CustomerRole.ADMIN, Status = CustomerStatus.ACTIVE };
        var fencingToken = Guid.NewGuid();

        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(adminPublicId);
        _currentUser.Role.Returns("ADMIN");
        _customerRepo.GetByPublicIdAsNoTrackingAsync(adminPublicId, Arg.Any<CancellationToken>()).Returns(admin);
        _clock.UtcNow.Returns(new DateTime(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc));

        var sut = CreateSut();
        var req = new InitiateDepositRequest("1000000000001001", 500m, "INR", "WIRE", "WIRE-99");

        // Replay 201
        _executor.ClaimIdempotencyAsync(9, "dep-replay", Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new IdempotencyClaimResult(IdempotencyClaimOutcome.Replay, CachedStatusCode: 201, CachedResponseBody: "{\"status\":\"COMPLETED\"}"));
        var replay = await sut.InitiateDepositAsync("dep-replay", req);
        replay.Value!.StatusCode.Should().Be(201);
        replay.Value.IsIdempotentReplay.Should().BeTrue();

        // Hash mismatch 422
        _executor.ClaimIdempotencyAsync(9, "dep-mismatch", Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new IdempotencyClaimResult(IdempotencyClaimOutcome.HashMismatch));
        var mismatch = await sut.InitiateDepositAsync("dep-mismatch", req);
        mismatch.Value!.StatusCode.Should().Be(422);
        mismatch.Value.ResponseBodyJson.Should().Contain("IDEMPOTENCY_KEY_REUSED_WITH_DIFFERENT_PAYLOAD");

        // In-progress 409
        _executor.ClaimIdempotencyAsync(9, "dep-busy", Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new IdempotencyClaimResult(IdempotencyClaimOutcome.InProgress));
        var busy = await sut.InitiateDepositAsync("dep-busy", req);
        busy.Value!.StatusCode.Should().Be(409);
        busy.Value.RetryAfterSeconds.Should().Be(2);

        // Claimed -> forwards admin ID, public ID, record ID, processing token
        _executor.ClaimIdempotencyAsync(9, "dep-ok", Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new IdempotencyClaimResult(IdempotencyClaimOutcome.Claimed, IdempotencyRecordId: 77, ProcessingToken: fencingToken));
        _executor.ExecuteFencedDepositAsync(9, adminPublicId, 77, fencingToken, req, Arg.Any<CancellationToken>())
            .Returns(new DepositExecutionResult(201, "{\"status\":\"COMPLETED\"}", IsIdempotentReplay: false));

        var ok = await sut.InitiateDepositAsync("dep-ok", req);
        ok.Value!.StatusCode.Should().Be(201);
        ok.Value.IsIdempotentReplay.Should().BeFalse();
        await _executor.Received(1).ExecuteFencedDepositAsync(9, adminPublicId, 77, fencingToken, req, Arg.Any<CancellationToken>());
    }
}
