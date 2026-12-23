using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterScope;

namespace ApiKeyManagement.TeamAccess.ReviewScope;

/// <param name="RequiresSignature">Signing is required unless the reviewer says otherwise (ADR-037 §2).</param>
public record ApproveScopeCommand(string Scope, bool RequiresSignature = true);

public interface IApproveScopeHandler
{
    Task<Result<ScopeOwnerResponse, Failure>> HandleAsync(
        ApproveScopeCommand command, CancellationToken cancel = default);
}

public class ApproveScopeHandler(
    ITeamRepository teams,
    IScopeCatalog scopes,
    TimeProvider clock
) : IApproveScopeHandler
{
    public async Task<Result<ScopeOwnerResponse, Failure>> HandleAsync(
        ApproveScopeCommand command, CancellationToken cancel = default)
    {
        var scope = await scopes.FindAsync(command.Scope, cancel);
        if (scope is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeNotFound);

        if (scope.Status != ScopeStatus.Pending)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeInvalidStateTransition);

        var team = scope.OwnerTeamId is { } ownerId ? await teams.FindAsync(ownerId, cancel) : null;
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        await scopes.ApproveAsync(scope.Name, command.RequiresSignature, cancel);
        team.RecordScopeApproved(scope.Name, command.RequiresSignature, clock.GetUtcNow());
        await teams.SaveChangesAsync(cancel);

        return new ScopeOwnerResponse(scope.Name, team.Id, ScopeStatus.Approved);
    }
}
