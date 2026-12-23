namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>Only an approved scope can be used by keys and grants (ADR-035 §6).</summary>
public enum ScopeStatus
{
    Approved,
    Pending
}

/// <param name="OwnerTeamId">Null when no team owns the scope.</param>
public record ScopeOwnership(string Name, Guid? OwnerTeamId, ScopeStatus Status);

public record TeamScope(string Name, ScopeStatus Status);

/// <summary>
/// The scope registry as seen by team ownership (ADR-035 §3, §6). Changes are committed with the
/// caller's unit of work.
/// </summary>
public interface IScopeCatalog
{
    /// <returns>Null when the registry has no such scope.</returns>
    Task<ScopeOwnership?> FindAsync(string name, CancellationToken cancel = default);

    Task ApproveAsync(string name, CancellationToken cancel = default);

    /// <summary>Deletes the entry, so the name can be registered again.</summary>
    Task RemoveAsync(string name, CancellationToken cancel = default);

    /// <summary>Gives an existing, unowned scope its owner.</summary>
    Task AssignOwnerAsync(string name, Guid ownerTeamId, CancellationToken cancel = default);

    /// <returns>Names of the team's approved scopes, in ordinal order.</returns>
    Task<IReadOnlyList<string>> ListOwnedByAsync(Guid teamId, CancellationToken cancel = default);

    /// <summary>A team's new scope, pending until a platform administrator approves it.</summary>
    /// <returns>Every scope of the team, pending ones included, in ordinal order.</returns>
    Task<IReadOnlyList<TeamScope>> ListRegisteredByAsync(Guid teamId, CancellationToken cancel = default);

    void Register(string name, Guid ownerTeamId, DateTimeOffset now);
}
