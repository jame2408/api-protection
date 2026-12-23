using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.RegisterTeam;

public record RegisterTeamCommand(
    string TenantId, string Name, string ConsumerId, IReadOnlyList<string>? AdminSubjects, Actor Actor);

public interface IRegisterTeamHandler
{
    Task<Result<TeamView, Failure>> HandleAsync(RegisterTeamCommand command, CancellationToken cancel = default);
}

public class RegisterTeamHandler(
    IConsumerValidator consumerValidator,
    ITeamRepository teams,
    TimeProvider clock
) : IRegisterTeamHandler
{
    public async Task<Result<TeamView, Failure>> HandleAsync(
        RegisterTeamCommand command, CancellationToken cancel = default)
    {
        var validation = await consumerValidator.ValidateAsync(command.TenantId, command.ConsumerId, cancel);
        if (!validation.IsValid)
            return FailureProvider.CreateFailure(validation.ErrorCode!);

        var name = Team.RequireName(command.Name);
        if (name.IsFailure)
            return name.Error;

        var admins = Team.RequireAdmins(command.AdminSubjects);
        if (admins.IsFailure)
            return admins.Error;

        if (await teams.ExistsNameAsync(command.TenantId, name.Value, cancel))
            return FailureProvider.CreateFailure(TeamFailureCodes.NameDuplicate);

        if (await teams.GetByConsumerAsync(command.TenantId, command.ConsumerId, cancel) is not null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ConsumerAlreadyLinked);

        var team = Team.Register(
            command.TenantId, name.Value, command.ConsumerId, admins.Value, clock.GetUtcNow());
        teams.Add(team);
        await teams.SaveChangesAsync(cancel);

        return TeamView.Full(team, team.IsAdmin(command.Actor.Id));
    }
}
