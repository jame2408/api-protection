using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterScope;

namespace ApiKeyManagement.TeamAccess.ReviewScope;

/// <param name="RequiresSignature">
/// When omitted: a pending scope requires signing (ADR-037 §2); a disabled one keeps what its keys already live with.
/// </param>
public record ApproveScopeCommand(string Scope, bool? RequiresSignature = null);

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

        if (scope.Status == ScopeStatus.Disabled)
            return await ReopenAsync(scope, command.RequiresSignature ?? scope.RequiresSignature, cancel);
        if (scope.Status != ScopeStatus.Pending)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeInvalidStateTransition);

        var team = scope.OwnerTeamId is { } ownerId ? await teams.FindAsync(ownerId, cancel) : null;
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        var requiresSignature = command.RequiresSignature ?? true;
        await scopes.ApproveAsync(scope.Name, requiresSignature, cancel);
        team.RecordScopeApproved(scope.Name, requiresSignature, clock.GetUtcNow());
        await teams.SaveChangesAsync(cancel);

        return new ScopeOwnerResponse(scope.Name, team.Id, ScopeStatus.Approved);
    }

    private async Task<Result<ScopeOwnerResponse, Failure>> ReopenAsync(
        ScopeOwnership scope, bool requiresSignature, CancellationToken cancel)
    {
        await scopes.ReopenAsync(scope.Name, requiresSignature, clock.GetUtcNow(), cancel);
        await teams.SaveChangesAsync(cancel);

        return new ScopeOwnerResponse(scope.Name, null, ScopeStatus.Approved);
    }
}
