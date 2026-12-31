namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>Consumer-side deduplication record.</summary>
public sealed record ProcessedEvent(string Consumer, Guid EventId, DateTimeOffset ProcessedAt);
