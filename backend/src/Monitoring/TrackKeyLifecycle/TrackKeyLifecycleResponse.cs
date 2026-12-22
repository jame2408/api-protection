namespace ApiKeyManagement.Monitoring.TrackKeyLifecycle;

/// <param name="Applied">False for unrelated or already processed events.</param>
public sealed record TrackKeyLifecycleResponse(bool Applied);
