using System.IdentityModel.Tokens.Jwt;
using BankingFundTransfer.Application.Common.Interfaces;

namespace BankingFundTransfer.API.Services;

public sealed class CurrentUserService : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public bool IsAuthenticated => _httpContextAccessor.HttpContext?.User?.Identity?.IsAuthenticated == true;

    public Guid? CustomerPublicId
    {
        get
        {
            var sub = _httpContextAccessor.HttpContext?.User?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
            return Guid.TryParse(sub, out var id) ? id : null;
        }
    }

    public string? Role => _httpContextAccessor.HttpContext?.User?.FindFirst("role")?.Value;

    public string? IpAddress => _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => _httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();

    public string? CorrelationId
    {
        get
        {
            var header = _httpContextAccessor.HttpContext?.Request.Headers["X-Correlation-ID"].ToString();
            return string.IsNullOrWhiteSpace(header) ? _httpContextAccessor.HttpContext?.TraceIdentifier : header;
        }
    }
}
