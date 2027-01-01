using System.Diagnostics.Metrics;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Telemetry;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Every instance counts the same busy keys; a deadlock would drop a whole batch.</summary>
[Collection(MessagingTestGroup.Name)]
public class TelemetryWriterConcurrencyTests(MessagingFixture fixture)
{
    private const int Rounds = 10;

    [Fact]
    public async Task InstancesCountingTheSameKeysInAnyOrder_LoseNothing()
    {
        Guid[] keys = [.. Enumerable.Range(0, 1000).Select(_ => Guid.NewGuid())];
        Guid[] reversed = [.. keys.Reverse()];

        for (var round = 0; round < Rounds; round++)
            await Task.WhenAll(FlushAsync(keys), FlushAsync(reversed), FlushAsync(keys), FlushAsync(reversed));

        using var scope = fixture.Factory.Services.CreateScope();
        var counts = await scope.ServiceProvider.GetRequiredService<AppDbContext>().UsageMinuteBuckets
            .Where(b => keys.Contains(b.KeyId)).Select(b => b.Requests).ToListAsync();
        counts.Should().HaveCount(keys.Length).And.OnlyContain(count => count == 4 * Rounds);
    }

    // 每次一個自己的緩衝區，等同一個獨立的實例。
    private async Task FlushAsync(Guid[] keys)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        var channel = new ValidationTelemetryChannel(
            Options.Create(new TelemetryOptions()), scope.ServiceProvider.GetRequiredService<IMeterFactory>());
        foreach (var key in keys)
            channel.Record(new ValidationAttempt(key, "tenant-writers", "10.0.0.1", now, Success: true));

        await ActivatorUtilities.CreateInstance<ValidationTelemetryWriter>(scope.ServiceProvider, channel).FlushAsync();
    }
}
