using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using System.Threading.RateLimiting;
using BankingFundTransfer.API.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BankingFundTransfer.API.Extensions;

public sealed class RateLimitingSettings
{
    public const string SectionName = "RateLimiting";

    public int AuthPermitLimit { get; set; } = 10;
    public int AuthWindowSeconds { get; set; } = 60;
    public int TransferPermitLimit { get; set; } = 15;
    public int TransferWindowSeconds { get; set; } = 60;
    public int DepositPermitLimit { get; set; } = 20;
    public int DepositWindowSeconds { get; set; } = 60;
    public int GlobalPermitLimit { get; set; } = 120;
    public int GlobalWindowSeconds { get; set; } = 60;
}

public static class RateLimitingExtensions
{
    public const string AuthPolicy = "AuthPolicy";
    public const string TransferPolicy = "TransferPolicy";
    public const string DepositPolicy = "DepositPolicy";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IServiceCollection AddApiRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<RateLimitingSettings>(configuration.GetSection(RateLimitingSettings.SectionName));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.OnRejected = async (context, cancellationToken) =>
            {
                var httpContext = context.HttpContext;
                var correlationId = httpContext.Items.TryGetValue(CorrelationIdMiddleware.ItemKey, out var idObj) && idObj is string id
                    ? id
                    : httpContext.TraceIdentifier;

                httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                httpContext.Response.ContentType = "application/problem+json";
                httpContext.Response.Headers[CorrelationIdMiddleware.HeaderName] = correlationId;

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    httpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                }

                var problem = new ProblemDetails
                {
                    Type = "https://httpstatuses.com/429",
                    Title = "RATE_LIMIT_EXCEEDED",
                    Status = StatusCodes.Status429TooManyRequests,
                    Detail = "Too many requests. Please slow down and try again later."
                };
                problem.Extensions["errorCode"] = "RATE_LIMIT_EXCEEDED";
                problem.Extensions["correlationId"] = correlationId;

                await httpContext.Response.WriteAsync(JsonSerializer.Serialize(problem, JsonOptions), cancellationToken);
            };

            options.AddPolicy(AuthPolicy, httpContext =>
            {
                var settings = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitingSettings>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"auth:{ResolveClientIp(httpContext)}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = settings.AuthPermitLimit,
                        Window = TimeSpan.FromSeconds(settings.AuthWindowSeconds),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            options.AddPolicy(TransferPolicy, httpContext =>
            {
                var settings = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitingSettings>>().Value;
                return RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"transfer:{ResolveUserOrIp(httpContext)}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = settings.TransferPermitLimit,
                        Window = TimeSpan.FromSeconds(settings.TransferWindowSeconds),
                        SegmentsPerWindow = 4,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            options.AddPolicy(DepositPolicy, httpContext =>
            {
                var settings = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitingSettings>>().Value;
                return RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"deposit:{ResolveUserOrIp(httpContext)}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = settings.DepositPermitLimit,
                        Window = TimeSpan.FromSeconds(settings.DepositWindowSeconds),
                        SegmentsPerWindow = 4,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                if (httpContext.Request.Path.StartsWithSegments("/health") ||
                    httpContext.Request.Path.StartsWithSegments("/swagger"))
                {
                    return RateLimitPartition.GetNoLimiter("excluded");
                }

                var settings = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitingSettings>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"global:{ResolveUserOrIp(httpContext)}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = settings.GlobalPermitLimit,
                        Window = TimeSpan.FromSeconds(settings.GlobalWindowSeconds),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });
        });

        return services;
    }

    private static string ResolveUserOrIp(HttpContext httpContext)
    {
        var sub = httpContext.User?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        return !string.IsNullOrWhiteSpace(sub) ? $"user:{sub}" : $"ip:{ResolveClientIp(httpContext)}";
    }

    private static string ResolveClientIp(HttpContext httpContext)
        => httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
