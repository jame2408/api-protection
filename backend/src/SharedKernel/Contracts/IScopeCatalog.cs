using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>Only an approved scope can be used by new keys and grants (ADR-035 §6).</summary>
public enum ScopeStatus
{
    Approved,
    Pending,

    /// <summary>Its owner was reclaimed: keys that hold it keep working, no new key can.</summary>
    Disabled
}

/// <param name="OwnerTeamId">Null when no team owns the scope.</param>
public record ScopeOwnership(string Name, Guid? OwnerTeamId, ScopeStatus Status, bool RequiresSignature);

/// <summary>How many non-terminal keys, and tenants holding them, a change of owner would affect.</summary>
public record ScopeKeyImpact(int Keys, int Tenants);

public record TeamScope(string Name, ScopeStatus Status, bool RequiresSignature);

/// <param name="CreatedAt">Null for scopes registered through configuration.</param>
public record ScopeRegistration(
    string Name, ScopeStatus Status, Guid? OwnerTeamId, DateTimeOffset? CreatedAt, bool RequiresSignature);

/// <summary>Null members do not restrict.</summary>
/// <param name="Name">Matches part of the name, ignoring case.</param>
public record ScopeRegistrationFilter(ScopeStatus? Status, bool? Owned, string? Name);

/// <summary>
/// The scope registry as seen by team ownership (ADR-035 §3, §6). Changes are committed with the
/// caller's unit of work.
/// </summary>
public interface IScopeCatalog
{
    /// <returns>Null when the registry has no such scope.</returns>
    Task<ScopeOwnership?> FindAsync(string name, CancellationToken cancel = default);

    Task ApproveAsync(string name, bool requiresSignature, CancellationToken cancel = default);

    /// <summary>Deletes the entry, so the name can be registered again.</summary>
    Task RemoveAsync(string name, CancellationToken cancel = default);

    /// <summary>
    /// Changes the owner of an existing scope: a team makes it Approved, no team makes it Disabled.
    /// </summary>
    Task SetOwnerAsync(string name, Guid? ownerTeamId, CancellationToken cancel = default);

    /// <summary>Disables a scope that no team owns.</summary>
    Task DisableAsync(string name, DateTimeOffset now, CancellationToken cancel = default);

    /// <summary>Opens a disabled scope to every tenant, with nobody owning it.</summary>
    Task ReopenAsync(string name, bool requiresSignature, DateTimeOffset now, CancellationToken cancel = default);

    /// <summary>Non-terminal keys holding the scope: disabling it stops them from being rotated.</summary>
    Task<ScopeKeyImpact> CountKeysAsync(string name, CancellationToken cancel = default);

    /// <returns>Names of the team's approved scopes, in ordinal order.</returns>
    Task<IReadOnlyList<string>> ListOwnedByAsync(Guid teamId, CancellationToken cancel = default);

    /// <summary>A team's new scope, pending until a platform administrator approves it.</summary>
    /// <returns>Every scope of the team, pending ones included, in ordinal order.</returns>
    Task<IReadOnlyList<TeamScope>> ListRegisteredByAsync(Guid teamId, CancellationToken cancel = default);

    /// <summary>Every scope of the platform, by name.</summary>
    Task<PageSlice<ScopeRegistration>> ListAsync(
        ScopeRegistrationFilter filter, PageRequest<string> page, CancellationToken cancel = default);

    /// <summary>
    /// Keys holding the scope that belong to anyone but this consumer: once it owns the scope they cannot be
    /// rotated without a grant.
    /// </summary>
    Task<ScopeKeyImpact> CountKeysOfOthersAsync(
        string name, string tenantId, string consumerId, CancellationToken cancel = default);

    /// <summary>Scopes of these teams that still await review.</summary>
    Task<int> CountPendingAsync(IReadOnlyList<Guid> teamIds, CancellationToken cancel = default);

    void Register(string name, Guid ownerTeamId, DateTimeOffset now);

    /// <summary>Non-terminal bearer keys holding the scope: requiring signatures would stop them.</summary>
    Task<ScopeKeyImpact> CountBearerKeysAsync(string name, CancellationToken cancel = default);

    /// <param name="auditTenantId">The tenant the change is recorded under.</param>
    Task SetSignatureRequirementAsync(
        string name, bool required, string auditTenantId, DateTimeOffset now, CancellationToken cancel = default);
}
