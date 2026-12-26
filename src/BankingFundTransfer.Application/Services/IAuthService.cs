using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Auth;

namespace BankingFundTransfer.Application.Services;

public interface IAuthService
{
    Task<Result<RegisterResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);
    Task<Result<AuthTokenResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
    Task<Result<AuthTokenResponse>> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);
    Task<Result<bool>> LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default);
}
