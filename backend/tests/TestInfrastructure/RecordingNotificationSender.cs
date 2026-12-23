using System.Collections.Concurrent;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.TestInfrastructure;

/// <summary>Captures delivered notifications so tests can assert on them; delivery can be made to fail.</summary>
public sealed class RecordingNotificationSender : INotificationSender
{
    private readonly ConcurrentQueue<Notification> _sent = new();

    private readonly ConcurrentDictionary<Func<Notification, bool>, byte> _failing = new();

    public IReadOnlyCollection<Notification> Sent => _sent;

    /// <summary>Matching notifications fail to deliver until the result is disposed.</summary>
    public IDisposable FailWhen(Func<Notification, bool> matches)
    {
        _failing[matches] = 0;
        return new Restore(() => _failing.TryRemove(matches, out _));
    }

    public Task<bool> SendAsync(Notification notification, CancellationToken cancel = default)
    {
        if (_failing.Keys.Any(matches => matches(notification)))
            return Task.FromResult(false);

        _sent.Enqueue(notification);
        return Task.FromResult(true);
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
