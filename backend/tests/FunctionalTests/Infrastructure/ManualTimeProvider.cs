namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>A clock the test moves, for backoffs that the frozen host clock would never reach.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    // 整秒起點：timestamptz 只存到微秒，避免讀回比對誤差。
    private DateTimeOffset _now = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
