using ApiKeyManagement.KeyLifecycle.Domain.Events;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>Reference data entry for the Scope Registry.</summary>
public class ScopeRegistryEntry(string scopeName) : IHasDomainEvents
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public string ScopeName { get; private set; } = scopeName;

    /// <summary>The team whose consent others need to use the scope; null means nobody's (ADR-035 §3).</summary>
    public Guid? OwnerTeamId { get; set; }

    public ScopeStatus Status { get; set; }

    /// <summary>A key holding the scope must be a signature key (ADR-037 §2).</summary>
    public bool RequiresSignature { get; set; }

    /// <summary>Null for scopes registered through configuration.</summary>
    public DateTimeOffset? CreatedAt { get; init; }

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

    public void ChangeSignatureRequirement(bool required, string auditTenantId, DateTimeOffset now)
    {
        RequiresSignature = required;
        _domainEvents.Add(new ScopeSignatureRequirementChanged(Guid.NewGuid(), now, ScopeName, required, auditTenantId));
    }

    /// <summary>For a scope nobody owns, so it goes to the platform's audit trail.</summary>
    public void Disable(DateTimeOffset now)
    {
        Status = ScopeStatus.Disabled;
        _domainEvents.Add(new ScopeDisabled(Guid.NewGuid(), now, ScopeName, PlatformSettings.PlatformId));
    }

    /// <summary>No team is left to record it under, so it goes to the platform's audit trail.</summary>
    public void Reopen(bool requiresSignature, DateTimeOffset now)
    {
        Status = ScopeStatus.Approved;
        RequiresSignature = requiresSignature;
        _domainEvents.Add(new ScopeReopened(
            Guid.NewGuid(), now, ScopeName, requiresSignature, PlatformSettings.PlatformId));
    }
}
