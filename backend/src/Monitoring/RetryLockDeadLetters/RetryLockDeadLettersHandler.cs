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
            var request = deadLetter.ToRequest();
            var result = await keyLockService.LockAsync(request, cancel);
            if (result.IsFailure)
            {
                deadLetter.RecordFailedAttempt(clock.GetUtcNow());

                // 中止後補鎖的意圖還沒告警過；重試次數用盡時告警一次，送出才記。
                if (deadLetter.EscalatedAt is null
                    && deadLetter.FailedAttempts >= options.Value.LockRetries
                    && await notificationSender.SendAsync(LockNotifications.RetriesExhausted(request), cancel))
                {
                    deadLetter.Escalate(clock.GetUtcNow());
                }
            }
            else if (result.Value == KeyLockOutcome.KeyRotating
                && !await notificationSender.SendAsync(LockNotifications.KeyRotating(request), cancel))
            {
                deadLetter.Defer(clock.GetUtcNow());
            }
            else
            {
                deadLetter.Complete(clock.GetUtcNow());
                completed++;
            }

            await deadLetterRepository.SaveAsync(deadLetter, cancel);
        }

        return new RetryLockDeadLettersResponse(completed);
    }
}
