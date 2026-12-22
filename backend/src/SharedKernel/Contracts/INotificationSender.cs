namespace ApiKeyManagement.SharedKernel.Contracts;

/// <param name="Data">Machine-readable details, e.g. ids and links.</param>
public sealed record Notification(
    string TenantId, string Subject, string Message, IReadOnlyDictionary<string, string> Data);

/// <summary>Outbound channel to the notification system.</summary>
public interface INotificationSender
{
    Task SendAsync(Notification notification, CancellationToken cancel = default);
}
