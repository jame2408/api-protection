using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.ListSecurityAlerts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.AcknowledgeSecurityAlert;

public record AcknowledgeSecurityAlertCommand(Guid AlertId, Actor Actor);

public interface IAcknowledgeSecurityAlertHandler
{
    Task<Result<SecurityAlertView, Failure>> HandleAsync(
        AcknowledgeSecurityAlertCommand command, CancellationToken cancel = default);
}

public class AcknowledgeSecurityAlertHandler(ISecurityEventAlertRepository repository, TimeProvider clock)
    : IAcknowledgeSecurityAlertHandler
{
    public async Task<Result<SecurityAlertView, Failure>> HandleAsync(
        AcknowledgeSecurityAlertCommand command, CancellationToken cancel = default)
    {
        var alert = await repository.GetAsync(command.AlertId, cancel);
        if (alert is null)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.NotFound);

        var acknowledged = alert.Acknowledge(command.Actor.Id, clock.GetUtcNow());
        if (acknowledged.IsFailure)
            return acknowledged.Error;

        await repository.SaveChangesAsync(cancel);

        return SecurityAlertView.From(alert);
    }
}
