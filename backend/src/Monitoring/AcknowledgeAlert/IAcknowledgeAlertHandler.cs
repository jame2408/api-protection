using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.AcknowledgeAlert;

public interface IAcknowledgeAlertHandler
{
    Task<Result<AcknowledgeAlertResponse, Failure>> HandleAsync(
        AcknowledgeAlertCommand command, CancellationToken cancel = default);
}
