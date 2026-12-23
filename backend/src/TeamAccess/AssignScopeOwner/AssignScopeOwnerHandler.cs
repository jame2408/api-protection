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
        if (scope.OwnerTeamId is not null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeAlreadyOwned);

        var team = await teams.FindAsync(command.TeamId, cancel);
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        await scopes.AssignOwnerAsync(command.Scope, team.Id, cancel);
        team.RecordScopeRegistered(command.Scope, clock.GetUtcNow());
        await teams.SaveChangesAsync(cancel);

        return new ScopeOwnerResponse(command.Scope, team.Id, scope.Status);
    }
}
