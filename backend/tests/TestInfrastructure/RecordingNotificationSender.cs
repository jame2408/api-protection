using System.Collections.Concurrent;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.TestInfrastructure;

/// <summary>Captures outgoing notifications so tests can assert on them.</summary>
public sealed class RecordingNotificationSender : INotificationSender
{
    private readonly ConcurrentQueue<Notification> _sent = new();

    public IReadOnlyCollection<Notification> Sent => _sent;

    public Task SendAsync(Notification notification, CancellationToken cancel = default)
    {
        _sent.Enqueue(notification);
        return Task.CompletedTask;
    }
}
