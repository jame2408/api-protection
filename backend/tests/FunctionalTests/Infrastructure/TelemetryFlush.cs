using ApiKeyManagement.Infrastructure.Telemetry;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public static class TelemetryFlush
{
    /// <summary>Writes everything buffered, as the background service would.</summary>
    public static async Task FlushTelemetryAsync(this IServiceProvider host)
    {
        await using var scope = host.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ValidationTelemetryWriter>().FlushAsync();
    }
}
