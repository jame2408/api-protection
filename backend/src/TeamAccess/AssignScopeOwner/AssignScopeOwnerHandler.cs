using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterScope;

namespace ApiKeyManagement.TeamAccess.AssignScopeOwner;

public record AssignScopeOwnerCommand(string Scope, Guid TeamId);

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

        var team = await teams.FindAsync(command.TeamId, cancel);
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        await scopes.SetOwnerAsync(scope.Name, team.Id, cancel);
        team.RecordScopeOwnerChanged(scope.Name, scope.OwnerTeamId, team.Id, clock.GetUtcNow());
        await teams.SaveChangesAsync(cancel);

        return new ScopeOwnerResponse(scope.Name, team.Id, scope.Status);
    }
}
