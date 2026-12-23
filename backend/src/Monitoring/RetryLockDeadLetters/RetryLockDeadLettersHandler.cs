using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Monitoring.RetryLockDeadLetters;

/// <summary>One attempt for every queued lock that has waited long enough.</summary>
public class RetryLockDeadLettersHandler(
    ILockRequestDeadLetterRepository deadLetterRepository,
    IKeyLockService keyLockService,
    INotificationSender notificationSender,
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

            // 中止後補鎖的意圖還沒告警過；重試次數用盡時告警一次。
            var exhausted = result.IsFailure
                && deadLetter.EscalatedAt is null
                && deadLetter.FailedAttempts >= options.Value.LockRetries;
            if (exhausted)
                deadLetter.Escalate(clock.GetUtcNow());

            await deadLetterRepository.SaveAsync(deadLetter, cancel);
            if (result.IsSuccess && result.Value == KeyLockOutcome.KeyRotating)
            {
                await notificationSender.SendAsync(
                    LockNotifications.KeyRotating(deadLetter.ToRequest()), cancel);
            }

            if (exhausted)
            {
                await notificationSender.SendAsync(
                    LockNotifications.RetriesExhausted(deadLetter.ToRequest()), cancel);
            }
        }

        return new RetryLockDeadLettersResponse(completed);
    }
}
