namespace ApiKeyManagement.SharedKernel.Contracts;

/// <param name="OwnerTeamId">Null for scopes registered through configuration.</param>
public record ScopeOwnership(string Name, Guid? OwnerTeamId);

/// <summary>
/// The scope registry as seen by team ownership (ADR-035 §3). Changes are committed with the
/// caller's unit of work.
/// </summary>
public interface IScopeCatalog
{
    /// <returns>Null when the registry has no such scope.</returns>
    Task<ScopeOwnership?> FindAsync(string name, CancellationToken cancel = default);

    /// <summary>Gives an existing, unowned scope its owner.</summary>
    Task AssignOwnerAsync(string name, Guid ownerTeamId, CancellationToken cancel = default);

    /// <returns>Names in ordinal order.</returns>
    Task<IReadOnlyList<string>> ListOwnedByAsync(Guid teamId, CancellationToken cancel = default);

    void Register(string name, Guid ownerTeamId);
}
