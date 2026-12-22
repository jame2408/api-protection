using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ResolveAlert;

public class ResolveAlertHandler(
    ISecurityAlertRepository repository,
    TimeProvider clock
) : IResolveAlertHandler
{
    public async Task<Result<ResolveAlertResponse, Failure>> HandleAsync(
        ResolveAlertCommand command, CancellationToken cancel = default)
    {
        var alert = await repository.GetAsync(command.AlertId, command.TenantId, cancel);
        if (alert is null)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.NotFound);

        var resolution = command.Resolution!;
        var now = clock.GetUtcNow();
        var resolved = alert.Resolve(command.Actor.Id, resolution, now);
        if (resolved.IsFailure)
            return resolved.Error;

        await repository.SaveChangesAsync(cancel);

        return new ResolveAlertResponse(alert.Id, alert.Status, command.Actor.Id, resolution, now);
    }
}
