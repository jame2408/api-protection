namespace ApiKeyManagement.TestInfrastructure;

/// <summary>Freezes GetUtcNow() at construction time so expiry-boundary scenarios
/// can hit exact guard equalities (frozen instant shared with the host via DI).</summary>
public sealed class FrozenTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _frozen = TruncateToMicroseconds(DateTimeOffset.UtcNow);

    public override DateTimeOffset GetUtcNow() => _frozen;

    // PostgreSQL timestamptz stores microseconds. Linux clocks report 100 ns ticks, so an
    // untruncated instant fails exact comparison after a DB round trip on ~90% of CI runs;
    // macOS clocks are already microsecond-grained, which hid this locally.
    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond));
}
