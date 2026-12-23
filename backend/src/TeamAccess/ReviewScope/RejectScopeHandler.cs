using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.ReviewScope;

public record RejectScopeCommand(string Scope, string? Reason);

public record RejectScopeResponse(string Name);

public interface IRejectScopeHandler
{
    Task<Result<RejectScopeResponse, Failure>> HandleAsync(
        RejectScopeCommand command, CancellationToken cancel = default);
}

public class RejectScopeHandler(
    ITeamRepository teams,
    IScopeCatalog scopes,
    TimeProvider clock
) : IRejectScopeHandler
{
    public async Task<Result<RejectScopeResponse, Failure>> HandleAsync(
        RejectScopeCommand command, CancellationToken cancel = default)
    {
        var reason = AccessGrant.RequireReason(command.Reason);
        if (reason.IsFailure)
            return reason.Error;

        var scope = await scopes.FindAsync(command.Scope, cancel);
        if (scope is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeNotFound);
        if (scope.Status != ScopeStatus.Pending)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeInvalidStateTransition);

        var team = scope.OwnerTeamId is { } ownerId ? await teams.FindAsync(ownerId, cancel) : null;
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        await scopes.RemoveAsync(scope.Name, cancel);
        team.RecordScopeRejected(scope.Name, reason.Value, clock.GetUtcNow());
        await teams.SaveChangesAsync(cancel);

        return new RejectScopeResponse(scope.Name);
    }
}
