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
    /// <summary>
    /// Per tenant, not per team: a tenant can register as many teams as it likes. Approved scopes do not
    /// count, as a platform administrator let each of them through.
    /// </summary>
    private const int MaxPendingPerTenant = 50;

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

        return await teams.InScopeRegistrationAsync(
            team.TenantId, () => RegisterSerializedAsync(team, name.Value, cancel), cancel);
    }

    private async Task<Result<ScopeOwnerResponse, Failure>> RegisterSerializedAsync(
        Team team, string name, CancellationToken cancel)
    {
        if (await scopes.FindAsync(name, cancel) is not null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeNameDuplicate);

        var tenantTeams = await teams.ListAllAsync(team.TenantId, cancel);
        if (await scopes.CountPendingAsync(tenantTeams.Select(t => t.Id).ToList(), cancel) >= MaxPendingPerTenant)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopePendingLimitExceeded);

        var now = clock.GetUtcNow();
        scopes.Register(name, team.Id, now);
        team.RecordScopeRegistered(name, now);
        await teams.SaveChangesAsync(cancel);

        return new ScopeOwnerResponse(name, team.Id, ScopeStatus.Pending);
    }
}
