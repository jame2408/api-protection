using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>Reference data entry for the Scope Registry.</summary>
public record ScopeRegistryEntry(string ScopeName)
{
    /// <summary>The team whose consent others need to use the scope; null means nobody's (ADR-035 §3).</summary>
    public Guid? OwnerTeamId { get; set; }

    public ScopeStatus Status { get; set; }

    /// <summary>A key holding the scope must be a signature key (ADR-037 §2).</summary>
    public bool RequiresSignature { get; set; }

    /// <summary>Null for scopes registered through configuration.</summary>
    public DateTimeOffset? CreatedAt { get; init; }
}
