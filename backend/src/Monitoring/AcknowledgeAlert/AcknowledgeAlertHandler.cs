using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.AcknowledgeAlert;

public class AcknowledgeAlertHandler(
    ISecurityAlertRepository repository,
    TimeProvider clock
) : IAcknowledgeAlertHandler
{
    public async Task<Result<AcknowledgeAlertResponse, Failure>> HandleAsync(
        AcknowledgeAlertCommand command, CancellationToken cancel = default)
    {
        var alert = await repository.GetAsync(command.AlertId, command.TenantId, cancel);
        if (alert is null)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.NotFound);

        var now = clock.GetUtcNow();
        var acknowledged = alert.Acknowledge(command.Actor.Id, now);
        if (acknowledged.IsFailure)
            return acknowledged.Error;

        await repository.SaveChangesAsync(cancel);

        return new AcknowledgeAlertResponse(alert.Id, alert.Status, command.Actor.Id, now);
    }
}
