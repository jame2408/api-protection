namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>Reference data entry for the Scope Registry.</summary>
public record ScopeRegistryEntry(string ScopeName)
{
    /// <summary>The team whose consent others need to use the scope; null means nobody's (ADR-035 §3).</summary>
    public Guid? OwnerTeamId { get; set; }
}
