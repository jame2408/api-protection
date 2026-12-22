namespace ApiKeyManagement.Monitoring;

/// <summary>Configuration section "Detection" (integration spec §4.6 retry strategy).</summary>
public sealed class DetectionOptions
{
    public const string SectionName = "Detection";

    public int LockRetries { get; set; } = 3;
    public TimeSpan LockRetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan DeadLetterRetryInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Exponential backoff: base, 2×base, 4×base, …</summary>
    public TimeSpan DelayBeforeRetry(int retry) => LockRetryBaseDelay * Math.Pow(2, retry - 1);
}
