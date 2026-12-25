namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>
/// What the rounds of key notices have to remember between them: when the last one ran, and when usage
/// could last not be relied on. A single row, shared by every replica and kept across restarts.
/// </summary>
public class KeyNoticeScanState
{
    private const int SingleRow = 1;

    // 每小時一輪；停了這麼久，期間的使用紀錄不能當作完整。
    private static readonly TimeSpan MaxGap = TimeSpan.FromHours(24);

    public int Id { get; private set; }

    public DateTimeOffset LastRunAt { get; private set; }

    /// <summary>Null while no outage has been seen.</summary>
    public DateTimeOffset? LastOutageAt { get; private set; }

    // EF Core
    private KeyNoticeScanState() { }

    public static KeyNoticeScanState Start(DateTimeOffset now)
        => new() { Id = SingleRow, LastRunAt = now.ToUniversalTime() };

    /// <param name="usageSilent">Usage used to be recorded and has not been lately.</param>
    public void Record(DateTimeOffset now, bool usageSilent)
    {
        // 背景工作自己停擺（整個服務停機）也算中斷：停機期間沒有人能記下使用紀錄。
        if (usageSilent || now - LastRunAt > MaxGap)
            LastOutageAt = now.ToUniversalTime();

        LastRunAt = now.ToUniversalTime();
    }
}
