using System.Text.Json;
using BankingFundTransfer.Application.Common.Interfaces;
using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Transfers;
using BankingFundTransfer.Domain.Enums;
using FluentValidation;

namespace BankingFundTransfer.Application.Services;

public interface ITransferService
{
    Task<Result<TransferExecutionResult>> InitiateTransferAsync(
        string? idempotencyKey,
        InitiateTransferRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class TransferService : ITransferService
{
    public const int MaxIdempotencyKeyLength = 128;

    private readonly ICurrentUser _currentUser;
    private readonly ICustomerRepository _customerRepository;
    private readonly ITransferExecutor _transferExecutor;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IValidator<InitiateTransferRequest> _validator;

    public TransferService(
        ICurrentUser currentUser,
        ICustomerRepository customerRepository,
        ITransferExecutor transferExecutor,
        IDateTimeProvider dateTimeProvider,
        IValidator<InitiateTransferRequest> validator)
    {
        _currentUser = currentUser;
        _customerRepository = customerRepository;
        _transferExecutor = transferExecutor;
        _dateTimeProvider = dateTimeProvider;
        _validator = validator;
    }

    public async Task<Result<TransferExecutionResult>> InitiateTransferAsync(
        string? idempotencyKey,
        InitiateTransferRequest request,
        CancellationToken cancellationToken = default)
    {
        // Pre-TX1 auth check — never cached.
        if (!_currentUser.IsAuthenticated || !_currentUser.CustomerPublicId.HasValue)
        {
            return Result<TransferExecutionResult>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authentication is required."));
        }

        // Pre-TX1 Idempotency-Key header validation — never cached.
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Trim().Length > MaxIdempotencyKeyLength)
        {
            return Result<TransferExecutionResult>.Failure(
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

            return Result<TransferExecutionResult>.Failure(
                new AppError(400, "VALIDATION_ERROR", "One or more validation errors occurred.", errors));
        }

        var customer = await _customerRepository.GetByPublicIdAsNoTrackingAsync(
            _currentUser.CustomerPublicId.Value,
            cancellationToken);

        if (customer is null)
        {
            return Result<TransferExecutionResult>.Failure(
                new AppError(401, "UNAUTHORIZED", "Authenticated customer was not found."));
        }

        if (customer.Status != CustomerStatus.ACTIVE)
        {
            return Result<TransferExecutionResult>.Failure(
                new AppError(403, "CUSTOMER_INACTIVE", "Customer account is not active."));
        }

        var normalizedKey = idempotencyKey.Trim();
        var requestHash = TransferRequestHasher.ComputeCanonicalHash(request);
        var nowUtc = _dateTimeProvider.UtcNow;

        // TX1: Claim idempotency key with fresh ProcessingToken fencing lease.
        var claim = await _transferExecutor.ClaimIdempotencyAsync(
            customer.Id,
            normalizedKey,
            requestHash,
            nowUtc,
            cancellationToken);

        switch (claim.Outcome)
        {
            case IdempotencyClaimOutcome.HashMismatch:
                return Result<TransferExecutionResult>.Success(
                    BuildProblemResult(
                        422,
                        "IDEMPOTENCY_KEY_REUSED_WITH_DIFFERENT_PAYLOAD",
                        "This Idempotency-Key was already used with a different transfer request payload.",
                        isReplay: false));

            case IdempotencyClaimOutcome.Replay:
                return Result<TransferExecutionResult>.Success(
                    new TransferExecutionResult(
                        claim.CachedStatusCode!.Value,
                        claim.CachedResponseBody!,
                        IsIdempotentReplay: true));

            case IdempotencyClaimOutcome.InProgress:
                return Result<TransferExecutionResult>.Success(
                    BuildProblemResult(
                        409,
                        "IDEMPOTENCY_REQUEST_IN_PROGRESS",
                        "A transfer with this Idempotency-Key is currently being processed. Please retry shortly.",
                        isReplay: false,
                        retryAfterSeconds: 2));

            case IdempotencyClaimOutcome.Claimed:
                var execution = await _transferExecutor.ExecuteFencedTransferAsync(
                    customer.Id,
                    claim.IdempotencyRecordId,
                    claim.ProcessingToken,
                    request,
                    cancellationToken);

                return Result<TransferExecutionResult>.Success(execution);

            default:
                throw new InvalidOperationException($"Unexpected idempotency claim outcome: {claim.Outcome}.");
        }
    }

    public static TransferExecutionResult BuildProblemResult(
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

        return new TransferExecutionResult(
            statusCode,
            JsonSerializer.Serialize(payload),
            isReplay,
            retryAfterSeconds);
    }
}
