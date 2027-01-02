using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using ApiKeyManagement.Infrastructure.Telemetry;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// Validation goes on without Redis, so nothing else tells operators that usage is no longer recorded
/// and the usage rules no longer fire.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public sealed class TelemetryDroppedMetricTests(MessagingFixture fixture)
{
    [Fact]
    public async Task AttemptsThatDoNotReachRedis_AreCounted_AndTheOthersAreNot()
    {
        await using var host = fixture.Factory.WithWebHostBuilder(builder => builder
            .UseSetting("Redis:ConnectionString", "127.0.0.1:1,connectTimeout=200,syncTimeout=200,asyncTimeout=200"));
        await using var scope = host.Services.CreateAsyncScope();
        var channel = new ValidationTelemetryChannel(
            Microsoft.Extensions.Options.Options.Create(new TelemetryOptions { ChannelCapacity = 3 }),
            host.Services.GetRequiredService<IMeterFactory>());
        var read = Listen(host.Services.GetRequiredService<IMeterFactory>());
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

        read().Should().Equal(new Dictionary<string, long> { ["buffer"] = 0, ["redis"] = 0, ["database"] = 0 });

        for (var i = 0; i < 5; i++)
            channel.Record(new ValidationAttempt(Guid.NewGuid(), "tenant-dropped", "10.0.0.1", now, Success: true));
        await ActivatorUtilities.CreateInstance<ValidationTelemetryWriter>(scope.ServiceProvider, channel).FlushAsync();

        read().Should().Equal(new Dictionary<string, long> { ["buffer"] = 2, ["redis"] = 3, ["database"] = 0 });
    }

    // 主機自己也有一個同名的計數器，沒有流量所以是 0；相加不影響結果。
    private static Func<Dictionary<string, long>> Listen(IMeterFactory factory)
    {
        var values = new ConcurrentDictionary<string, long>();
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Name == "apikeymgmt.validation_telemetry.dropped" && instrument.Meter.Scope == factory)
                    l.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
            values.AddOrUpdate((string)tags[0].Value!, value, (_, sum) => sum + value));
        listener.Start();

        return () =>
        {
            values.Clear();
            listener.RecordObservableInstruments();

            return new Dictionary<string, long>
            {
                ["buffer"] = values["buffer"],
                ["redis"] = values["redis"],
                ["database"] = values["database"],
            };
        };
    }
}
