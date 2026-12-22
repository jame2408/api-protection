using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>
/// ADR-032 §4: scheduling, scoping and logging only. A failing run is logged and the next round
/// still happens.
/// </summary>
public abstract class PollingBackgroundService(
    IServiceScopeFactory scopeFactory,
    TimeSpan interval,
    ILogger logger) : BackgroundService
{
    protected abstract Task RunOnceAsync(CancellationToken cancel);

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval);
        do
        {
            await RunOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Runs one job in its own scope, so one job's failure cannot affect another.</summary>
    protected async Task RunJobAsync(
        string job, Func<IServiceProvider, Task> run, CancellationToken cancel)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await run(scope.ServiceProvider);
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            logger.LogError(ex, "Background job {Job} failed; retrying on the next round", job);
        }
    }
}
