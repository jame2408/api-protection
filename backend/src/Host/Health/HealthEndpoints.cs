using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ApiKeyManagement.Api.Health;

/// <summary>
/// ADR-034 §3: anonymous probes whose body is the status word only. RabbitMQ and Redis stay out of
/// readiness — keys can still be validated without them. In OIDC mode the signing keys join it.
/// </summary>
public static class HealthEndpoints
{
    // MassTransit 也登記健康檢查，readiness 只挑自己的標籤。
    public const string ReadinessTag = "api-ready";

    private static readonly TimeSpan DatabaseTimeout = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddReadinessChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", tags: [ReadinessTag], timeout: DatabaseTimeout);
        return services;
    }

    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        var unlimited = new RateLimitMetadata(RateLimitClass.Exempt);
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous()
            .WithMetadata(unlimited);
        app.MapHealthChecks(
                "/health/ready",
                new HealthCheckOptions
                {
                    Predicate = check => check.Tags.Contains(ReadinessTag),
                    ResultStatusCodes =
                    {
                        [HealthStatus.Degraded] = StatusCodes.Status503ServiceUnavailable,
                    },
                })
            .AllowAnonymous()
            .WithMetadata(unlimited);
    }

    private sealed class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancel = default)
            => await db.Database.CanConnectAsync(cancel)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy();
    }
}
