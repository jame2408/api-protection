namespace ApiKeyManagement.SharedKernel.Contracts;

/// <param name="OwnerTeamId">Null for scopes registered through configuration.</param>
public record ScopeOwnership(string Name, Guid? OwnerTeamId);

/// <summary>
/// The scope registry as seen by team ownership (ADR-035 §3). Changes are committed with the
/// caller's unit of work.
/// </summary>
public interface IScopeCatalog
{
    void Register(string name, Guid ownerTeamId);
}
