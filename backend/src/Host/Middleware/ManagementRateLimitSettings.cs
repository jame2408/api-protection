using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// This replica's copy of the platform settings, re-read every <see cref="Lifetime"/> so that limiting a
/// request costs no query. One request does the re-reading; the others go on with the copy. When the
/// settings cannot be read the last ones stay in force, the defaults if there never were any.
/// </summary>
public sealed class ManagementRateLimitSettings(TimeProvider clock, ILogger<ManagementRateLimitSettings> logger)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(3);

    private volatile PlatformSettingsSnapshot _current = PlatformSettings.Defaults;
    private long _staleAt = long.MinValue;
    private int _reading;

    /// <param name="request">The services of the request that happens to do the re-reading.</param>
    public ValueTask<PlatformSettingsSnapshot> CurrentAsync(IServiceProvider request)
        => clock.GetTimestamp() < Volatile.Read(ref _staleAt) || Interlocked.Exchange(ref _reading, 1) == 1
            ? ValueTask.FromResult(_current)
            : new ValueTask<PlatformSettingsSnapshot>(ReadAsync(request));

    private async Task<PlatformSettingsSnapshot> ReadAsync(IServiceProvider request)
    {
        try
        {
            // 這份結果是大家共用的，不能因為觸發讀取的那個請求中斷就取消。
            using var timeout = new CancellationTokenSource(ReadTimeout);
            var read = await request.GetRequiredService<IPlatformSettingsReader>().ReadAsync(timeout.Token);
            // 有人直接改資料庫寫入 0 時，不能讓每個請求都失敗、連設定頁都進不去。
            var usable = PlatformSettings.IsValid(read);
            if (!usable)
                StartupLog.RateLimitSettingsInvalid(logger);
            _current = usable ? read : PlatformSettings.Defaults;
        }
        catch (Exception exception)
        {
            StartupLog.RateLimitSettingsUnreadable(logger, exception);
        }
        finally
        {
            Volatile.Write(ref _staleAt, clock.GetTimestamp() + (long)(Lifetime.TotalSeconds * clock.TimestampFrequency));
            Volatile.Write(ref _reading, 0);
        }

        return _current;
    }
}
