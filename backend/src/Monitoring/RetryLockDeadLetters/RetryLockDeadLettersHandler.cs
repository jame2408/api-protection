using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Monitoring.RetryLockDeadLetters;

/// <summary>One attempt for every queued lock that has waited long enough.</summary>
public class RetryLockDeadLettersHandler(
    ILockRequestDeadLetterRepository deadLetterRepository,
    IKeyLockService keyLockService,
    IOptions<DetectionOptions> options,
    TimeProvider clock
) : IRetryLockDeadLettersHandler
{
    public async Task<Result<RetryLockDeadLettersResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        var due = await deadLetterRepository.GetDueAsync(
            clock.GetUtcNow() - options.Value.DeadLetterRetryInterval, cancel);
        var completed = 0;

        foreach (var deadLetter in due)
        {
            var result = await keyLockService.LockAsync(deadLetter.ToRequest(), cancel);
            if (result.IsSuccess)
            {
                deadLetter.Complete(clock.GetUtcNow());
                completed++;
            }
            else
            {
                deadLetter.RecordFailedAttempt(clock.GetUtcNow());
            }

            await deadLetterRepository.SaveAsync(deadLetter, cancel);
        }

        return new RetryLockDeadLettersResponse(completed);
    }
}
