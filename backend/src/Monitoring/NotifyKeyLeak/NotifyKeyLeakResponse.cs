namespace ApiKeyManagement.Monitoring.NotifyKeyLeak;

/// <param name="Notified">False for unrelated or already processed events.</param>
public sealed record NotifyKeyLeakResponse(bool Notified);
