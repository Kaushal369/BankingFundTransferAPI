namespace BankingFundTransfer.Application.DTOs.Deposits;

public sealed record InitiateDepositRequest(
    string DestinationAccountNumber,
    decimal Amount,
    string Currency,
    string DepositChannel,
    string ExternalReference,
    string? Description = null);

public sealed record DepositResponse(
    Guid DepositId,
    string ReferenceNumber,
    string TransactionType,
    string Status,
    Guid DestinationAccountId,
    string DestinationMaskedAccountNumber,
    decimal Amount,
    string Currency,
    decimal BalanceBefore,
    decimal BalanceAfter,
    string DepositChannel,
    string ExternalReference,
    string? Description,
    Guid InitiatedByAdminId,
    DateTime InitiatedAtUtc,
    DateTime CompletedAtUtc);

public sealed record DepositExecutionResult(
    int StatusCode,
    string ResponseBodyJson,
    bool IsIdempotentReplay,
    int? RetryAfterSeconds = null);
