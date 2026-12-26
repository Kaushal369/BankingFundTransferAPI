namespace BankingFundTransfer.Application.DTOs.Transfers;

/// <summary>
/// Source account is resolved strictly server-side from the authenticated JWT customer claim —
/// never accepted from an untrusted request field.
/// </summary>
public sealed record InitiateTransferRequest(
    string DestinationAccountNumber,
    decimal Amount,
    string Currency,
    string? Description = null);

public sealed record TransferResponse(
    Guid TransferId,
    string ReferenceNumber,
    string Status,
    Guid SourceAccountId,
    string DestinationMaskedAccountNumber,
    decimal Amount,
    string Currency,
    decimal SourceBalanceAfter,
    string? Description,
    DateTime InitiatedAtUtc,
    DateTime CompletedAtUtc);

public sealed record TransferExecutionResult(
    int StatusCode,
    string ResponseBodyJson,
    bool IsIdempotentReplay,
    int? RetryAfterSeconds = null);
