using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.RetryLockDeadLetters;

public interface IRetryLockDeadLettersHandler
{
    Task<Result<RetryLockDeadLettersResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}
