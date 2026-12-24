using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain.Events;

/// <summary>A disabled scope opened to every tenant again.</summary>
public record ScopeReopened(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string Scope,
    bool RequiresSignature,
    string TenantId
) : ITenantScopedEvent;
