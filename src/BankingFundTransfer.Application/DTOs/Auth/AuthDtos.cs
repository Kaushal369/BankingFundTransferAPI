namespace BankingFundTransfer.Application.DTOs.Auth;

public sealed record RegisterRequest(
    string FullName,
    string Email,
    string PhoneNumber,
    string Password);

public sealed record LoginRequest(
    string Email,
    string Password);

public sealed record RefreshTokenRequest(
    string RefreshToken);

public sealed record LogoutRequest(
    string RefreshToken);

public sealed record DefaultAccountSummaryDto(
    Guid AccountId,
    string MaskedAccountNumber,
    string AccountType,
    string Currency,
    string Status);

public sealed record RegisterResponse(
    Guid CustomerId,
    string FullName,
    string Email,
    string PhoneNumber,
    string Status,
    DateTime CreatedAtUtc,
    DefaultAccountSummaryDto DefaultAccount);

public sealed record AuthTokenResponse(
    string AccessToken,
    int ExpiresInSeconds,
    string RefreshToken,
    string TokenType = "Bearer");
