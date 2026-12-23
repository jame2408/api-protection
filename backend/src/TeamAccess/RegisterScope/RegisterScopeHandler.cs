using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.RegisterScope;

public record RegisterScopeCommand(string TenantId, Guid TeamId, string Name, Actor Actor);

public record ScopeOwnerResponse(string Name, Guid? OwnerTeamId, ScopeStatus Status);

public interface IRegisterScopeHandler
{
    Task<Result<ScopeOwnerResponse, Failure>> HandleAsync(
        RegisterScopeCommand command, CancellationToken cancel = default);
}

public class RegisterScopeHandler(
    ITeamRepository teams,
    IScopeCatalog scopes,
    TimeProvider clock
) : IRegisterScopeHandler
{
    public async Task<Result<ScopeOwnerResponse, Failure>> HandleAsync(
        RegisterScopeCommand command, CancellationToken cancel = default)
    {
        var team = await teams.GetByIdAsync(command.TeamId, command.TenantId, cancel);
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        if (!team.IsAdmin(command.Actor.Id))
            return FailureProvider.CreateFailure(TeamFailureCodes.Forbidden);

        var name = ScopeName.Require(command.Name);
        if (name.IsFailure)
            return name.Error;

        if (await scopes.FindAsync(name.Value, cancel) is not null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeNameDuplicate);

        var now = clock.GetUtcNow();
        scopes.Register(name.Value, team.Id, now);
        team.RecordScopeRegistered(name.Value, now);
        await teams.SaveChangesAsync(cancel);

        return new ScopeOwnerResponse(name.Value, team.Id, ScopeStatus.Pending);
    }
}
