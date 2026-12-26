using System.Text.Json;
using BankingFundTransfer.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;

namespace BankingFundTransfer.API.Middleware;

public sealed class GlobalExceptionMiddleware
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = 499;
            }
        }
        catch (DomainException ex)
        {
            var correlationId = GetCorrelationId(context);
            _logger.LogWarning(
                ex,
                "Domain exception {ErrorCode} occurred. CorrelationId: {CorrelationId}",
                ex.ErrorCode,
                correlationId);

            await WriteProblemAsync(
                context,
                StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                ex.Message,
                correlationId);
        }
        catch (Exception ex)
        {
            var correlationId = GetCorrelationId(context);
            _logger.LogError(
                ex,
                "Unhandled exception occurred while processing {Method} {Path}. CorrelationId: {CorrelationId}",
                context.Request.Method,
                context.Request.Path,
                correlationId);

            // Never leak stack traces, SQL errors, or internal exception details in responses.
            await WriteProblemAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "INTERNAL_SERVER_ERROR",
                "An unexpected error occurred.",
                correlationId);
        }
    }

    private static string GetCorrelationId(HttpContext context)
    {
        return context.Items.TryGetValue(CorrelationIdMiddleware.ItemKey, out var value) && value is string id
            ? id
            : context.TraceIdentifier;
    }

    private static async Task WriteProblemAsync(
        HttpContext context,
        int statusCode,
        string errorCode,
        string detail,
        string correlationId)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";
        context.Response.Headers[CorrelationIdMiddleware.HeaderName] = correlationId;

        var problem = new ProblemDetails
        {
            Type = $"https://httpstatuses.com/{statusCode}",
            Title = errorCode,
            Status = statusCode,
            Detail = detail
        };
        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["correlationId"] = correlationId;

        await context.Response.WriteAsync(JsonSerializer.Serialize(problem, JsonOptions));
    }
}
