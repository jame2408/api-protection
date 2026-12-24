using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterScope;

namespace ApiKeyManagement.TeamAccess.AssignScopeOwner;

public record AssignScopeOwnerCommand(string Scope, Guid? TeamId, bool Force);

/// <summary>Either the new ownership, or what the change would break and nothing was changed.</summary>
public record AssignScopeOwnerResponse(ScopeOwnerResponse? Assigned, ScopeKeyImpact? InUse);

public interface IAssignScopeOwnerHandler
{
    Task<Result<AssignScopeOwnerResponse, Failure>> HandleAsync(
        AssignScopeOwnerCommand command, CancellationToken cancel = default);
}

public class AssignScopeOwnerHandler(
    ITeamRepository teams,
    IAccessGrantRepository grants,
    IScopeCatalog scopes,
    TimeProvider clock
) : IAssignScopeOwnerHandler
{
    public Task<Result<AssignScopeOwnerResponse, Failure>> HandleAsync(
        AssignScopeOwnerCommand command, CancellationToken cancel = default)
        => grants.InScopeOwnershipAsync(changing: true, () => ChangeOwnerAsync(command, cancel), cancel);

    private async Task<Result<AssignScopeOwnerResponse, Failure>> ChangeOwnerAsync(
        AssignScopeOwnerCommand command, CancellationToken cancel)
    {
        var scope = await scopes.FindAsync(command.Scope, cancel);
        if (scope is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeNotFound);
        if (scope.Status == ScopeStatus.Pending)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeInvalidStateTransition);
        // 無主但仍開放的 scope，不指定團隊就是要停用它。
        if (scope.OwnerTeamId == command.TeamId && (command.TeamId is not null || scope.Status == ScopeStatus.Disabled))
            return new AssignScopeOwnerResponse(
                new ScopeOwnerResponse(scope.Name, scope.OwnerTeamId, scope.Status), InUse: null);

        var newOwner = command.TeamId is { } teamId ? await teams.FindAsync(teamId, cancel) : null;
        if (command.TeamId is not null && newOwner is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        if (scope.OwnerTeamId is { } currentOwnerId
            && await grants.ExistsActiveWithScopeAsync(currentOwnerId, scope.Name, cancel))
        {
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeInActiveGrant);
        }

        if (!command.Force)
        {
            // 收回會停用 scope：持有它的金鑰都無法再輪替。
            var impact = newOwner is null
                ? await scopes.CountKeysAsync(scope.Name, cancel)
                : await scopes.CountKeysOfOthersAsync(scope.Name, newOwner.TenantId, newOwner.ConsumerId, cancel);
            if (impact.Keys > 0)
                return new AssignScopeOwnerResponse(Assigned: null, impact);
        }

        if (newOwner is null && scope.OwnerTeamId is null)
        {
            await scopes.DisableAsync(scope.Name, clock.GetUtcNow(), cancel);
            await teams.SaveChangesAsync(cancel);

            return new AssignScopeOwnerResponse(
                new ScopeOwnerResponse(scope.Name, null, ScopeStatus.Disabled), InUse: null);
        }

        // 平台級事件歸屬擁有團隊的租戶；收回為無主時歸原擁有者。
        var auditTeam = newOwner
            ?? (scope.OwnerTeamId is { } previousId ? await teams.FindAsync(previousId, cancel) : null);
        if (auditTeam is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        await scopes.SetOwnerAsync(scope.Name, newOwner?.Id, cancel);
        auditTeam.RecordScopeOwnerChanged(scope.Name, scope.OwnerTeamId, newOwner?.Id, clock.GetUtcNow());
        await teams.SaveChangesAsync(cancel);

        var status = newOwner is null ? ScopeStatus.Disabled : ScopeStatus.Approved;
        return new AssignScopeOwnerResponse(new ScopeOwnerResponse(scope.Name, newOwner?.Id, status), InUse: null);
    }
}
