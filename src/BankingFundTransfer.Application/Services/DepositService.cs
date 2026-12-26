using System.Text.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Deposits;
using BankingFundTransfer.Domain.Enums;
using FluentValidation;

namespace BankingFundTransfer.Application.Services;

public interface IDepositService
{
    Task<Result<DepositExecutionResult>> InitiateDepositAsync(
        string? idempotencyKey,
        InitiateDepositRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class DepositService : IDepositService
{
    public const int MaxIdempotencyKeyLength = TransferService.MaxIdempotencyKeyLength;

    private readonly ICurrentUser _currentUser;
    private readonly ICustomerRepository _customerRepository;
    private readonly IDepositExecutor _depositExecutor;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IValidator<InitiateDepositRequest> _validator;

    public DepositService(
        ICurrentUser currentUser,
        ICustomerRepository customerRepository,
        IDepositExecutor depositExecutor,
        IDateTimeProvider dateTimeProvider,
        IValidator<InitiateDepositRequest> validator)
    {
        _currentUser = currentUser;
        _customerRepository = customerRepository;
        _depositExecutor = depositExecutor;
        _dateTimeProvider = dateTimeProvider;
        _validator = validator;
    }

    public async Task<Result<DepositExecutionResult>> InitiateDepositAsync(
        string? idempotencyKey,
        InitiateDepositRequest request,
        CancellationToken cancellationToken = default)
    {
        // Pre-TX1 authentication & role claim check — never cached.
        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<DepositExecutionResult>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        if (!string.Equals(_currentUser.Role, nameof(CustomerRole.ADMIN), StringComparison.Ordinal))
        {
            return Result<DepositExecutionResult>.Failure(
                new AppError(403, "FORBIDDEN", "Only an authorized administrator can initiate deposits."));
        }

        // Pre-TX1 Idempotency-Key header validation — never cached.
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Trim().Length > MaxIdempotencyKeyLength)
        {
            return Result<DepositExecutionResult>.Failure(
                new AppError(
                    400,
                    "INVALID_IDEMPOTENCY_KEY",
                    $"Idempotency-Key header is required and must be between 1 and {MaxIdempotencyKeyLength} characters."));
        }

        // Pre-TX1 payload validation — never cached.
        var validation = await _validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

            return Result<DepositExecutionResult>.Failure(
                new AppError(400, "VALIDATION_ERROR", "One or more validation errors occurred.", errors));
        }

        // Defense-in-depth: reload admin record to enforce revocation/demotion immediately even before JWT expiry.
        var admin = await _customerRepository.GetByPublicIdAsNoTrackingAsync(
            _currentUser.CustomerPublicId.Value,
            cancellationToken);

        if (admin is null)
        {
            return Result<DepositExecutionResult>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authenticated administrator was not found."));
        }

        if (admin.Status != CustomerStatus.ACTIVE)
        {
            return Result<DepositExecutionResult>.Failure(
                new AppError(403, "CUSTOMER_INACTIVE", "Administrator account is not active."));
        }

        if (admin.Role != CustomerRole.ADMIN)
        {
            return Result<DepositExecutionResult>.Failure(
                new AppError(403, "FORBIDDEN", "Only an authorized administrator can initiate deposits."));
        }

        var normalizedKey = idempotencyKey.Trim();
        var requestHash = DepositRequestHasher.ComputeCanonicalHash(request);
        var nowUtc = _dateTimeProvider.UtcNow;

        // TX1: Claim deposit idempotency key (OperationType = 'DEPOSIT') with fresh ProcessingToken lease.
        var claim = await _depositExecutor.ClaimIdempotencyAsync(
            admin.Id,
            normalizedKey,
            requestHash,
            nowUtc,
            cancellationToken);

        switch (claim.Outcome)
        {
            case IdempotencyClaimOutcome.HashMismatch:
                return Result<DepositExecutionResult>.Success(
                    BuildProblemResult(
                        422,
                        "IDEMPOTENCY_KEY_REUSED_WITH_DIFFERENT_PAYLOAD",
                        "This Idempotency-Key was already used with a different deposit request payload.",
                        isReplay: false));

            case IdempotencyClaimOutcome.Replay:
                return Result<DepositExecutionResult>.Success(
                    new DepositExecutionResult(
                        claim.CachedStatusCode!.Value,
                        claim.CachedResponseBody!,
                        IsIdempotentReplay: true));

            case IdempotencyClaimOutcome.InProgress:
                return Result<DepositExecutionResult>.Success(
                    BuildProblemResult(
                        409,
                        "IDEMPOTENCY_REQUEST_IN_PROGRESS",
                        "A deposit with this Idempotency-Key is currently being processed. Please retry shortly.",
                        isReplay: false,
                        retryAfterSeconds: 2));

            case IdempotencyClaimOutcome.Claimed:
                var execution = await _depositExecutor.ExecuteFencedDepositAsync(
                    admin.Id,
                    admin.PublicId,
                    claim.IdempotencyRecordId,
                    claim.ProcessingToken,
                    request,
                    cancellationToken);

                return Result<DepositExecutionResult>.Success(execution);

            default:
                throw new InvalidOperationException($"Unexpected idempotency claim outcome: {claim.Outcome}.");
        }
    }

    public static DepositExecutionResult BuildProblemResult(
        int statusCode,
        string errorCode,
        string detail,
        bool isReplay,
        int? retryAfterSeconds = null)
    {
        var payload = new
        {
            status = statusCode,
            title = errorCode,
            detail,
            errorCode
        };

        return new DepositExecutionResult(
            statusCode,
            JsonSerializer.Serialize(payload),
            isReplay,
            retryAfterSeconds);
    }
}
