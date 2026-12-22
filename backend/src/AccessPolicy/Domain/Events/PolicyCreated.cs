using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.Domain.Events;

public record PolicyCreated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PolicyId,
    Guid KeyId,
    IReadOnlyList<string> IpAllowlist,
    RateLimitConfig RateLimitConfig) : IDomainEvent;
