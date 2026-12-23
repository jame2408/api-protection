using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.DecideAccessGrant;

public record GrantCommand(
    string TenantId, Guid GrantId, Actor Actor, string? Reason = null, IReadOnlyList<string>? Scopes = null);

/// <summary>The transitions a team administrator makes on an existing grant (detailed-design §2.1).</summary>
public interface IAccessGrantWorkflowHandler
{
    Task<Result<AccessGrantView, Failure>> ApproveAsync(GrantCommand command, CancellationToken cancel = default);

    Task<Result<AccessGrantView, Failure>> RejectAsync(GrantCommand command, CancellationToken cancel = default);

    Task<Result<AccessGrantView, Failure>> AmendAsync(GrantCommand command, CancellationToken cancel = default);

    Task<Result<AccessGrantView, Failure>> ApproveAmendmentAsync(
        GrantCommand command, CancellationToken cancel = default);

    Task<Result<AccessGrantView, Failure>> RejectAmendmentAsync(
        GrantCommand command, CancellationToken cancel = default);
}

public class AccessGrantWorkflowHandler(
    IAccessGrantRepository grants,
    ITeamRepository teams,
    IScopeCatalog scopeCatalog,
    TimeProvider clock
) : IAccessGrantWorkflowHandler
{
    private enum Side { Provider, Consumer }

    public Task<Result<AccessGrantView, Failure>> ApproveAsync(
        GrantCommand command, CancellationToken cancel = default)
        => ApproveScopesAsync(command, grant => grant.Approve(command.Actor, clock.GetUtcNow()), cancel);

    public Task<Result<AccessGrantView, Failure>> RejectAsync(
        GrantCommand command, CancellationToken cancel = default)
        => ApplyAsync(
            command, Side.Provider,
            WithReason(command, (grant, reason) => grant.Reject(reason, command.Actor, clock.GetUtcNow())),
            cancel);

    public async Task<Result<AccessGrantView, Failure>> AmendAsync(
        GrantCommand command, CancellationToken cancel = default)
    {
        var scopes = AccessGrant.RequireScopes(command.Scopes);
        if (scopes.IsFailure)
            return scopes.Error;

        var grant = await grants.GetByIdAsync(command.GrantId, command.TenantId, cancel);
        if (grant is null)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.NotFound);

        var owned = await scopeCatalog.ListOwnedByAsync(grant.ProviderTeamId, cancel);

        return await ApplyAsync(
            command, Side.Consumer,
            tracked => scopes.Value.Except(owned, StringComparer.Ordinal).Any()
                ? FailureProvider.CreateFailure(AccessGrantFailureCodes.ScopeNotOwnedByProvider)
                : tracked.RequestAmendment(scopes.Value, clock.GetUtcNow()),
            cancel);
    }

    public Task<Result<AccessGrantView, Failure>> ApproveAmendmentAsync(
        GrantCommand command, CancellationToken cancel = default)
        => ApproveScopesAsync(
            command, grant => grant.ApproveAmendment(command.Actor, clock.GetUtcNow()), cancel);

    public Task<Result<AccessGrantView, Failure>> RejectAmendmentAsync(
        GrantCommand command, CancellationToken cancel = default)
        => ApplyAsync(
            command, Side.Provider,
            WithReason(command, (grant, reason) => grant.RejectAmendment(reason, command.Actor, clock.GetUtcNow())),
            cancel);

    // 申請之後 scope 可能已轉移或收回；核准與擁有者變更互斥（INV-9）。
    private Task<Result<AccessGrantView, Failure>> ApproveScopesAsync(
        GrantCommand command, Func<AccessGrant, Result<AccessGrant, Failure>> approve, CancellationToken cancel)
        => grants.InScopeOwnershipAsync(
            changing: false, () => ApplyAsync(command, Side.Provider, approve, cancel, requireOwnedScopes: true), cancel);

    private static Func<AccessGrant, Result<AccessGrant, Failure>> WithReason(
        GrantCommand command, Func<AccessGrant, string, Result<AccessGrant, Failure>> transition)
        => grant =>
        {
            var reason = AccessGrant.RequireReason(command.Reason);

            return reason.IsFailure ? reason.Error : transition(grant, reason.Value);
        };

    private async Task<Result<AccessGrantView, Failure>> ApplyAsync(
        GrantCommand command, Side side, Func<AccessGrant, Result<AccessGrant, Failure>> transition,
        CancellationToken cancel, bool requireOwnedScopes = false)
    {
        var grant = await grants.GetByIdAsync(command.GrantId, command.TenantId, cancel);
        if (grant is null)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.NotFound);

        var provider = await teams.GetByIdAsync(grant.ProviderTeamId, command.TenantId, cancel);
        var consumer = await teams.GetByIdAsync(grant.ConsumerTeamId, command.TenantId, cancel);
        if (provider is null || consumer is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        if (!(side == Side.Provider ? provider : consumer).IsAdmin(command.Actor.Id))
            return FailureProvider.CreateFailure(TeamFailureCodes.Forbidden);

        var result = transition(grant);
        if (result.IsFailure)
            return result.Error;

        if (requireOwnedScopes
            && grant.Scopes.Except(
                await scopeCatalog.ListOwnedByAsync(provider.Id, cancel), StringComparer.Ordinal).Any())
        {
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ScopeNotOwnedByProvider);
        }

        await grants.SaveChangesAsync(cancel);

        return AccessGrantView.From(grant, provider, consumer, command.Actor.Id);
    }
}
