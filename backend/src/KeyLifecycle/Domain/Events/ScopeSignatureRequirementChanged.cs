using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain.Events;

/// <param name="TenantId">The owning team's tenant, or the reserved one for scopes nobody owns.</param>
public record ScopeSignatureRequirementChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string Scope,
    bool Required,
    string TenantId
) : ITenantScopedEvent;
