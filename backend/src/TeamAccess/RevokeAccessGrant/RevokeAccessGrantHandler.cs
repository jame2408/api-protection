using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.RevokeAccessGrant;

/// <param name="IsPlatformSecurity">SecurityAdmin and PlatformAdmin revoke without being team administrators.</param>
public record RevokeAccessGrantCommand(
    string TenantId, Guid GrantId, string? Reason, Actor Actor, bool IsPlatformSecurity);

public interface IRevokeAccessGrantHandler
{
    Task<Result<AccessGrantView, Failure>> HandleAsync(
        RevokeAccessGrantCommand command, CancellationToken cancel = default);
}

public class RevokeAccessGrantHandler(
    IAccessGrantRepository grants,
    ITeamRepository teams,
    TimeProvider clock
) : IRevokeAccessGrantHandler
{
    public async Task<Result<AccessGrantView, Failure>> HandleAsync(
        RevokeAccessGrantCommand command, CancellationToken cancel = default)
    {
        var grant = await grants.GetByIdAsync(command.GrantId, command.TenantId, cancel);
        if (grant is null)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.NotFound);

        var provider = await teams.GetByIdAsync(grant.ProviderTeamId, command.TenantId, cancel);
        var consumer = await teams.GetByIdAsync(grant.ConsumerTeamId, command.TenantId, cancel);
        if (provider is null || consumer is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        if (!command.IsPlatformSecurity && !provider.IsAdmin(command.Actor.Id))
            return FailureProvider.CreateFailure(TeamFailureCodes.Forbidden);

        var reason = AccessGrant.RequireReason(command.Reason);
        if (reason.IsFailure)
            return reason.Error;

        var revoked = grant.Revoke(reason.Value, command.Actor, clock.GetUtcNow());
        if (revoked.IsFailure)
            return revoked.Error;

        await grants.SaveChangesAsync(cancel);

        return AccessGrantView.From(grant, provider, consumer, command.Actor.Id);
    }
}
