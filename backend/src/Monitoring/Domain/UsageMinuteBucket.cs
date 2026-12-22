namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>Requests of one key within one minute; the raw material of its baseline.</summary>
public class UsageMinuteBucket
{
    public Guid KeyId { get; private set; }

    public DateTimeOffset MinuteStart { get; private set; }

    public long Requests { get; private set; }

    private UsageMinuteBucket() { }

    public UsageMinuteBucket(Guid keyId, DateTimeOffset minuteStart, long requests)
    {
        KeyId = keyId;
        MinuteStart = minuteStart;
        Requests = requests;
    }

    public static DateTimeOffset MinuteOf(DateTimeOffset time)
    {
        var utc = time.ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMinute));
    }
}
