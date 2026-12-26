using System.Text.Json;
using BankingFundTransfer.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BankingFundTransfer.API.Extensions;

public static class HealthCheckExtensions
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IServiceCollection AddApiHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: new[] { "live" })
            .AddDbContextCheck<BankingDbContext>("database", tags: new[] { "ready" });

        return services;
    }

    public static IEndpointRouteBuilder MapApiHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health", CreateOptions(_ => true))
            .AllowAnonymous()
            .DisableRateLimiting();

        endpoints.MapHealthChecks("/health/live", CreateOptions(check => check.Tags.Contains("live")))
            .AllowAnonymous()
            .DisableRateLimiting();

        endpoints.MapHealthChecks("/health/ready", CreateOptions(check => check.Tags.Contains("ready")))
            .AllowAnonymous()
            .DisableRateLimiting();

        return endpoints;
    }

    private static HealthCheckOptions CreateOptions(Func<HealthCheckRegistration, bool> predicate)
    {
        return new HealthCheckOptions
        {
            Predicate = predicate,
            ResponseWriter = async (context, report) =>
            {
                context.Response.ContentType = "application/json";

                // Never expose connection strings, hostnames, or exception messages in health output.
                var payload = new
                {
                    status = report.Status.ToString(),
                    checks = report.Entries.Select(entry => new
                    {
                        name = entry.Key,
                        status = entry.Value.Status.ToString()
                    })
                };

                await context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
            }
        };
    }
}
