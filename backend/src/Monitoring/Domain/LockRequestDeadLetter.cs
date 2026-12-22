using System.Text.Json;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>A LockKey call that exhausted its retries; retried until it succeeds.</summary>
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

    public void RecordFailedAttempt(DateTimeOffset now) => LastAttemptAt = now;

    public void Complete(DateTimeOffset now)
    {
        LastAttemptAt = now;
        CompletedAt = now;
    }
}
