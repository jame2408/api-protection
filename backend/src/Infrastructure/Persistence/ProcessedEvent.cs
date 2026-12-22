namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>Consumer-side deduplication record (context-integration-spec §7.2).</summary>
public sealed record ProcessedEvent(string Consumer, Guid EventId, DateTimeOffset ProcessedAt);
