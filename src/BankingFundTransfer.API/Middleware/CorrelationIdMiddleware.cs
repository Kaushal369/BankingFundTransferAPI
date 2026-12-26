using System.Text.RegularExpressions;
using Serilog.Context;

namespace BankingFundTransfer.API.Middleware;

public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-ID";
    public const string ItemKey = "CorrelationId";
    public const int MaxLength = 64;

    private static readonly Regex ValidCorrelationIdRegex = new("^[A-Za-z0-9._-]+$", RegexOptions.Compiled);

    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ResolveCorrelationId(context.Request.Headers[HeaderName].ToString());
        context.Items[ItemKey] = correlationId;
        context.TraceIdentifier = correlationId;
        context.Response.Headers[HeaderName] = correlationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (_logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await _next(context);
        }
    }

    public static string ResolveCorrelationId(string? incomingValue)
    {
        if (!string.IsNullOrWhiteSpace(incomingValue))
        {
            var trimmed = incomingValue.Trim();
            if (trimmed.Length <= MaxLength && ValidCorrelationIdRegex.IsMatch(trimmed))
            {
                return trimmed;
            }
        }

        return Guid.NewGuid().ToString("D");
    }
}
