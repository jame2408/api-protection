using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.ListSecurityAlerts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ResolveSecurityAlert;

public record ResolveSecurityAlertCommand(Guid AlertId, Actor Actor, string? Resolution);

public interface IResolveSecurityAlertHandler
{
    Task<Result<SecurityAlertView, Failure>> HandleAsync(
        ResolveSecurityAlertCommand command, CancellationToken cancel = default);
}

public class ResolveSecurityAlertHandler(ISecurityEventAlertRepository repository, TimeProvider clock)
    : IResolveSecurityAlertHandler
{
    public async Task<Result<SecurityAlertView, Failure>> HandleAsync(
        ResolveSecurityAlertCommand command, CancellationToken cancel = default)
    {
        var alert = await repository.GetAsync(command.AlertId, cancel);
        if (alert is null)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.NotFound);

        var resolved = alert.Resolve(command.Actor.Id, command.Resolution, clock.GetUtcNow());
        if (resolved.IsFailure)
            return resolved.Error;

        await repository.SaveChangesAsync(cancel);

        return SecurityAlertView.From(alert);
    }
}
