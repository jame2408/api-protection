using System.Threading.Channels;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.Telemetry;

/// <summary>Bounded in-process buffer between the validation path and the writer.</summary>
public sealed class ValidationTelemetryChannel(IOptions<TelemetryOptions> options) : IValidationTelemetry
{
    private readonly Channel<ValidationAttempt> _channel = Channel.CreateBounded<ValidationAttempt>(
        new BoundedChannelOptions(options.Value.ChannelCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
        });

    public ChannelReader<ValidationAttempt> Reader => _channel.Reader;

    public void Record(ValidationAttempt attempt) => _channel.Writer.TryWrite(attempt);
}
