using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.ChangeAdmins;

public record ChangeAdminsCommand(string TenantId, Guid TeamId, IReadOnlyList<string>? AdminSubjects, Actor Actor);

public interface IChangeAdminsHandler
{
    Task<Result<TeamView, Failure>> HandleAsync(ChangeAdminsCommand command, CancellationToken cancel = default);
}

public class ChangeAdminsHandler(ITeamRepository teams, TimeProvider clock) : IChangeAdminsHandler
{
    public async Task<Result<TeamView, Failure>> HandleAsync(
        ChangeAdminsCommand command, CancellationToken cancel = default)
    {
        var team = await teams.GetByIdAsync(command.TeamId, command.TenantId, cancel);
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        var admins = Team.RequireAdmins(command.AdminSubjects);
        if (admins.IsFailure)
            return admins.Error;

        team.ChangeAdmins(admins.Value, clock.GetUtcNow());
        await teams.SaveChangesAsync(cancel);

        return TeamView.Full(team, team.IsAdmin(command.Actor.Id));
    }
}
