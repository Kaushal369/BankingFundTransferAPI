using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Options;
using BankingFundTransfer.Application.DTOs.Transfers;
using BankingFundTransfer.Application.Services;
using BankingFundTransfer.Application.Validators.Transfers;
using BankingFundTransfer.Domain.Entities;
using BankingFundTransfer.Domain.Enums;
using BankingFundTransfer.Domain.Exceptions;
using BankingFundTransfer.Domain.Helpers;
using BankingFundTransfer.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace BankingFundTransfer.UnitTests.Transfers;

public class TransferUnitTests
{
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly ICustomerRepository _customerRepo = Substitute.For<ICustomerRepository>();
    private readonly ITransferExecutor _executor = Substitute.For<ITransferExecutor>();
    private readonly IDateTimeProvider _clock = Substitute.For<IDateTimeProvider>();
    private readonly IOptions<TransferLimitOptions> _limitOptions = Options.Create(new TransferLimitOptions
    {
        MinTransferAmount = 1.00m,
        MaxSingleTransferAmount = 100000.00m,
        DefaultDailyTransferLimitAmount = 200000.00m,
        BusinessTimeZoneId = "Asia/Kolkata"
    });

    private TransferService CreateSut() => new(
        _currentUser,
        _customerRepo,
        _executor,
        _clock,
        new InitiateTransferRequestValidator(_limitOptions));

    [Fact]
    public void RequestHasher_ShouldBeDeterministicAndSensitiveToChanges()
    {
        var req1 = new InitiateTransferRequest(" 1000000000001002 ", 100.0m, "inr", " Rent ");
        var req2 = new InitiateTransferRequest("1000000000001002", 100.00m, "INR", "Rent");
        var reqDiffAmount = new InitiateTransferRequest("1000000000001002", 100.01m, "INR", "Rent");

        TransferRequestHasher.ComputeCanonicalHash(req1)
            .Should().Be(TransferRequestHasher.ComputeCanonicalHash(req2));
        TransferRequestHasher.ComputeCanonicalHash(req1)
            .Should().NotBe(TransferRequestHasher.ComputeCanonicalHash(reqDiffAmount));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(0.50)]
    [InlineData(100000.01)]
    [InlineData(10.123)]
    public void Validator_ShouldRejectInvalidTransferAmounts(decimal amount)
    {
        var validator = new InitiateTransferRequestValidator(_limitOptions);
        var result = validator.Validate(new InitiateTransferRequest("1000000000001002", amount, "INR"));
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(AccountStatus.PENDING_ACTIVATION, false, false)]
    [InlineData(AccountStatus.ACTIVE, true, true)]
    [InlineData(AccountStatus.DEBIT_FROZEN, false, true)]
    [InlineData(AccountStatus.FULL_FROZEN, false, false)]
    [InlineData(AccountStatus.CLOSED, false, false)]
    public void AccountFreezeRules_ShouldEnforceGranularStatusPolicy(
        AccountStatus status,
        bool expectedCanSend,
        bool expectedCanReceive)
    {
        var account = new Account { Status = status };
        account.CanSendTransfer().Should().Be(expectedCanSend);
        account.CanReceiveTransfer().Should().Be(expectedCanReceive);
    }

    [Fact]
    public void LedgerInvariantChecker_ShouldValidateBalancedDoubleEntryAndRejectInvalidSets()
    {
        var tx = new Transaction
        {
            Id = 1,
            TransactionType = TransactionType.TRANSFER,
            Status = TransactionStatus.COMPLETED,
            SourceAccountId = 10,
            DestinationAccountId = 20,
            Amount = 500.00m,
            Currency = "INR"
        };

        var debit = new TransactionEntry
        {
            TransactionId = 1,
            AccountId = 10,
            EntryType = EntryType.DEBIT,
            Amount = 500.00m,
            Currency = "INR",
            BalanceBefore = 1000.00m,
            BalanceAfter = 500.00m
        };

        var credit = new TransactionEntry
        {
            TransactionId = 1,
            AccountId = 20,
            EntryType = EntryType.CREDIT,
            Amount = 500.00m,
            Currency = "INR",
            BalanceBefore = 200.00m,
            BalanceAfter = 700.00m
        };

        // Valid pair passes
        var validAct = () => LedgerInvariantChecker.EnsureBalancedTransfer(tx, new[] { debit, credit });
        validAct.Should().NotThrow();

        // Only 1 entry fails
        var singleAct = () => LedgerInvariantChecker.EnsureBalancedTransfer(tx, new[] { debit });
        singleAct.Should().Throw<DomainException>().Where(e => e.ErrorCode == "LEDGER_ENTRY_COUNT_MISMATCH");

        // Wrong math fails
        var badCredit = new TransactionEntry
        {
            TransactionId = 1,
            AccountId = 20,
            EntryType = EntryType.CREDIT,
            Amount = 500.00m,
            Currency = "INR",
            BalanceBefore = 200.00m,
            BalanceAfter = 699.99m
        };
        var badMathAct = () => LedgerInvariantChecker.EnsureBalancedTransfer(tx, new[] { debit, badCredit });
        badMathAct.Should().Throw<DomainException>().Where(e => e.ErrorCode == "LEDGER_CREDIT_MATH_INVALID");
    }

    [Fact]
    public async Task TransientDbRetryHelper_ShouldRetryUpToMaxAttemptsAndSucceed()
    {
        var attempts = 0;

        var result = await TransientDbRetryHelper.ExecuteWithRetryAsync(
            (attempt, _) =>
            {
                attempts = attempt;
                if (attempt < 3)
                {
                    throw new InvalidOperationException("Simulated deadlock");
                }
                return Task.FromResult("ok");
            },
            isRetryable: ex => ex is InvalidOperationException,
            maxAttempts: 3,
            delayProvider: _ => TimeSpan.Zero);

        result.Should().Be("ok");
        attempts.Should().Be(3);
    }

    [Fact]
    public async Task TransientDbRetryHelper_ShouldThrowWhenRetriesExhausted()
    {
        var attempts = 0;

        var act = async () => await TransientDbRetryHelper.ExecuteWithRetryAsync<string>(
            (attempt, _) =>
            {
                attempts = attempt;
                throw new InvalidOperationException("Simulated lock timeout");
            },
            isRetryable: ex => ex is InvalidOperationException,
            maxAttempts: 3,
            delayProvider: _ => TimeSpan.Zero);

        await act.Should().ThrowAsync<InvalidOperationException>();
        attempts.Should().Be(3);
    }

    [Fact]
    public async Task TransferService_PreTx1Errors_ShouldNeverClaimIdempotency()
    {
        var sut = CreateSut();

        // 401 unauthenticated
        _currentUser.IsAuthenticated.Returns(false);
        var unauth = await sut.InitiateTransferAsync("key-1", new InitiateTransferRequest("1000000000001002", 50m, "INR"));
        unauth.IsSuccess.Should().BeFalse();
        unauth.Error!.StatusCode.Should().Be(401);

        // 400 missing Idempotency-Key
        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(Guid.NewGuid());
        var missingKey = await sut.InitiateTransferAsync("   ", new InitiateTransferRequest("1000000000001002", 50m, "INR"));
        missingKey.IsSuccess.Should().BeFalse();
        missingKey.Error!.StatusCode.Should().Be(400);

        // 400 invalid amount
        var badAmount = await sut.InitiateTransferAsync("key-2", new InitiateTransferRequest("1000000000001002", 0m, "INR"));
        badAmount.IsSuccess.Should().BeFalse();
        badAmount.Error!.StatusCode.Should().Be(400);

        await _executor.DidNotReceiveWithAnyArgs().ClaimIdempotencyAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task TransferService_ShouldHandleReplayHashMismatchAndInProgress()
    {
        var customerPublicId = Guid.NewGuid();
        var customer = new Customer { Id = 1, PublicId = customerPublicId, Status = CustomerStatus.ACTIVE };
        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(customerPublicId);
        _customerRepo.GetByPublicIdAsNoTrackingAsync(customerPublicId, Arg.Any<CancellationToken>()).Returns(customer);
        _clock.UtcNow.Returns(new DateTime(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc));

        var sut = CreateSut();
        var req = new InitiateTransferRequest("1000000000001002", 100m, "INR");

        // Replay 201
        _executor.ClaimIdempotencyAsync(1, "k-replay", Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new IdempotencyClaimResult(IdempotencyClaimOutcome.Replay, CachedStatusCode: 201, CachedResponseBody: "{\"status\":\"COMPLETED\"}"));
        var replay = await sut.InitiateTransferAsync("k-replay", req);
        replay.Value!.StatusCode.Should().Be(201);
        replay.Value.IsIdempotentReplay.Should().BeTrue();

        // Hash mismatch 422
        _executor.ClaimIdempotencyAsync(1, "k-mismatch", Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new IdempotencyClaimResult(IdempotencyClaimOutcome.HashMismatch));
        var mismatch = await sut.InitiateTransferAsync("k-mismatch", req);
        mismatch.Value!.StatusCode.Should().Be(422);
        mismatch.Value.ResponseBodyJson.Should().Contain("IDEMPOTENCY_KEY_REUSED_WITH_DIFFERENT_PAYLOAD");

        // Active lease 409
        _executor.ClaimIdempotencyAsync(1, "k-busy", Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new IdempotencyClaimResult(IdempotencyClaimOutcome.InProgress));
        var busy = await sut.InitiateTransferAsync("k-busy", req);
        busy.Value!.StatusCode.Should().Be(409);
        busy.Value.RetryAfterSeconds.Should().Be(2);
    }

    [Fact]
    public async Task TransferService_WhenClaimed_ShouldPassProcessingTokenToExecutor()
    {
        var customerPublicId = Guid.NewGuid();
        var customer = new Customer { Id = 7, PublicId = customerPublicId, Status = CustomerStatus.ACTIVE };
        var fencingToken = Guid.NewGuid();

        _currentUser.IsAuthenticated.Returns(true);
        _currentUser.CustomerPublicId.Returns(customerPublicId);
        _customerRepo.GetByPublicIdAsNoTrackingAsync(customerPublicId, Arg.Any<CancellationToken>()).Returns(customer);
        _clock.UtcNow.Returns(new DateTime(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc));

        _executor.ClaimIdempotencyAsync(7, "k-ok", Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new IdempotencyClaimResult(IdempotencyClaimOutcome.Claimed, IdempotencyRecordId: 99, ProcessingToken: fencingToken));

        _executor.ExecuteFencedTransferAsync(7, 99, fencingToken, Arg.Any<InitiateTransferRequest>(), Arg.Any<CancellationToken>())
            .Returns(new TransferExecutionResult(201, "{\"status\":\"COMPLETED\"}", IsIdempotentReplay: false));

        var sut = CreateSut();
        var result = await sut.InitiateTransferAsync("k-ok", new InitiateTransferRequest("1000000000001002", 250m, "INR"));

        result.Value!.StatusCode.Should().Be(201);
        result.Value.IsIdempotentReplay.Should().BeFalse();
        await _executor.Received(1).ExecuteFencedTransferAsync(7, 99, fencingToken, Arg.Any<InitiateTransferRequest>(), Arg.Any<CancellationToken>());
    }
}
