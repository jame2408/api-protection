using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterScope;

namespace ApiKeyManagement.TeamAccess.AssignScopeOwner;

public record AssignScopeOwnerCommand(string Scope, Guid? TeamId);

public interface IAssignScopeOwnerHandler
{
    Task<Result<ScopeOwnerResponse, Failure>> HandleAsync(
        AssignScopeOwnerCommand command, CancellationToken cancel = default);
}

public class AssignScopeOwnerHandler(
    ITeamRepository teams,
    IScopeCatalog scopes,
    TimeProvider clock
) : IAssignScopeOwnerHandler
{
    public async Task<Result<ScopeOwnerResponse, Failure>> HandleAsync(
        AssignScopeOwnerCommand command, CancellationToken cancel = default)
    {
        var scope = await scopes.FindAsync(command.Scope, cancel);
        if (scope is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeNotFound);
        if (scope.Status == ScopeStatus.Pending)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeAwaitingReview);
        if (scope.OwnerTeamId == command.TeamId)
            return new ScopeOwnerResponse(scope.Name, scope.OwnerTeamId, scope.Status);

        var newOwner = command.TeamId is { } teamId ? await teams.FindAsync(teamId, cancel) : null;
        if (command.TeamId is not null && newOwner is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        // 平台級事件歸屬擁有團隊的租戶；收回為無主時歸原擁有者。
        var auditTeam = newOwner
            ?? (scope.OwnerTeamId is { } previousId ? await teams.FindAsync(previousId, cancel) : null);
        if (auditTeam is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        await scopes.SetOwnerAsync(scope.Name, newOwner?.Id, cancel);
        auditTeam.RecordScopeOwnerChanged(scope.Name, scope.OwnerTeamId, newOwner?.Id, clock.GetUtcNow());
        await teams.SaveChangesAsync(cancel);

        return new ScopeOwnerResponse(scope.Name, newOwner?.Id, scope.Status);
    }
}
