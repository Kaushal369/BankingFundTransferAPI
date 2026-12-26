using BankingFundTransfer.Domain.Entities;

namespace BankingFundTransfer.Application.Common.Interfaces;

public interface IPasswordHasherService
{
    string HashPassword(Customer customer, string plainPassword);
    PasswordVerifyResult VerifyPassword(Customer customer, string hashedPassword, string providedPassword);
}

public enum PasswordVerifyResult
{
    Failed,
    Success,
    SuccessRehashNeeded
}

public interface IJwtTokenService
{
    (string AccessToken, int ExpiresInSeconds, DateTime ExpiresAtUtc) GenerateAccessToken(Customer customer);
}

public interface IRefreshTokenGenerator
{
    string GenerateToken();
    string HashToken(string rawToken);
}

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? CustomerPublicId { get; }
    string? Role { get; }
    string? IpAddress { get; }
    string? UserAgent { get; }
    string? CorrelationId { get; }
}
