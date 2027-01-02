using System.Diagnostics.Metrics;
using System.Threading.Channels;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.Telemetry;

/// <summary>Bounded in-process buffer between the validation path and the writer.</summary>
public sealed class ValidationTelemetryChannel : IValidationTelemetry
{
    public const string MeterName = "ApiKeyManagement.ValidationTelemetry";

    private readonly Channel<ValidationAttempt> _channel;
    private long _bufferDropped;
    private long _redisDropped;
    private long _databaseDropped;

    public ValidationTelemetryChannel(IOptions<TelemetryOptions> options, IMeterFactory meterFactory)
    {
        _channel = Channel.CreateBounded<ValidationAttempt>(
            new BoundedChannelOptions(options.Value.ChannelCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
            },
            _ => Interlocked.Increment(ref _bufferDropped));
        // 觀察式計數器從啟動就有 0 值；一般計數器在第一次發生前不存在，告警規則會漏掉第一次。
        meterFactory.Create(MeterName).CreateObservableCounter(
            "apikeymgmt.validation_telemetry.dropped",
            () => new[]
            {
                Dropped(ref _bufferDropped, "buffer"),
                Dropped(ref _redisDropped, "redis"),
                Dropped(ref _databaseDropped, "database"),
            });
    }

    public ChannelReader<ValidationAttempt> Reader => _channel.Reader;

    public void Record(ValidationAttempt attempt) => _channel.Writer.TryWrite(attempt);

    public void CountNotInRedis(int attempts) => Interlocked.Add(ref _redisDropped, attempts);

    public void CountNotInDatabase(int attempts) => Interlocked.Add(ref _databaseDropped, attempts);

    private static Measurement<long> Dropped(ref long attempts, string store)
        => new(Interlocked.Read(ref attempts), new KeyValuePair<string, object?>("store", store));
}
