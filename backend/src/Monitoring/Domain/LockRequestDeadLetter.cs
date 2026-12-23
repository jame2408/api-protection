using System.Text.Json;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>
/// A pending LockKey call. Stored with the alert, removed when the immediate lock succeeds,
/// otherwise retried until it does.
/// </summary>
public class LockRequestDeadLetter : Entity<Guid>
{
    public string TenantId { get; private set; } = string.Empty;

    public Guid KeyId { get; private set; }

    public string RuleId { get; private set; } = string.Empty;

    public string Severity { get; private set; } = string.Empty;

    public string Reason { get; private set; } = string.Empty;

    public DateTimeOffset DetectedAt { get; private set; }

    public string Evidence { get; private set; } = "{}";

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastAttemptAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>Failures seen by the retry job.</summary>
    public int FailedAttempts { get; private set; }

    /// <summary>Set once the retries are exhausted and the Critical notification went out.</summary>
    public DateTimeOffset? EscalatedAt { get; private set; }

    private LockRequestDeadLetter() { }

    private LockRequestDeadLetter(KeyLockRequest request, DateTimeOffset now) : base(Guid.NewGuid())
    {
        TenantId = request.TenantId;
        KeyId = request.KeyId;
        RuleId = request.RuleId;
        Severity = request.Severity;
        Reason = request.Reason;
        DetectedAt = request.DetectedAt;
        Evidence = request.Evidence.GetRawText();
        CreatedAt = now;
        LastAttemptAt = now;
    }

    public static LockRequestDeadLetter From(KeyLockRequest request, DateTimeOffset now) => new(request, now);

    public KeyLockRequest ToRequest()
    {
        using var evidence = JsonDocument.Parse(Evidence);
        return new KeyLockRequest(
            TenantId, KeyId, RuleId, Severity, Reason, DetectedAt, evidence.RootElement.Clone());
    }

    public void RecordFailedAttempt(DateTimeOffset now)
    {
        LastAttemptAt = now;
        FailedAttempts++;
    }

    /// <summary>Waits one more retry interval without counting a failed lock.</summary>
    public void Defer(DateTimeOffset now) => LastAttemptAt = now;

    /// <summary>The Critical notification did not get through: the next failed retry sends it again.</summary>
    public void AwaitEscalation(int lockRetries, DateTimeOffset now)
    {
        LastAttemptAt = now;
        FailedAttempts = Math.Max(FailedAttempts, lockRetries);
    }

    public void Escalate(DateTimeOffset now)
    {
        LastAttemptAt = now;
        EscalatedAt = now;
    }

    public void Complete(DateTimeOffset now)
    {
        LastAttemptAt = now;
        CompletedAt = now;
    }
}
