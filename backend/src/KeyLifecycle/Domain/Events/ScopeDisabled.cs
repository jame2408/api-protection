using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain.Events;

/// <summary>A scope that no team owned was closed to new keys.</summary>
public record ScopeDisabled(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string Scope,
    string TenantId
) : ITenantScopedEvent;
