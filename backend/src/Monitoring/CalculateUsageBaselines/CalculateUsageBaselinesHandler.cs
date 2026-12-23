using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.CalculateUsageBaselines;

/// <summary>Recomputes every baseline past its observation period from the last seven days.</summary>
public class CalculateUsageBaselinesHandler(
    IUsageBaselineRepository repository,
    TimeProvider clock
) : ICalculateUsageBaselinesHandler
{
    public async Task<Result<CalculateUsageBaselinesResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        var now = clock.GetUtcNow();
        // 進行中的這一分鐘還沒收完，不計。
        var until = UsageMinuteBucket.MinuteOf(now);
        var since = until - UsageBaseline.ObservationPeriod;
        var calculated = 0;

        foreach (var keyId in await repository.ListCalculableAsync(now - UsageBaseline.ObservationPeriod, cancel))
        {
            var buckets = await repository.GetMinuteBucketsAsync(keyId, since, until, cancel);
            if (await repository.InKeyScopeAsync(keyId, () => RecalculateAsync(keyId, buckets), cancel))
                calculated++;
        }

        await repository.DeleteMinuteBucketsBeforeAsync(since, cancel);

        return new CalculateUsageBaselinesResponse(calculated);

        async Task<bool> RecalculateAsync(Guid keyId, IReadOnlyList<UsageMinuteBucket> buckets)
        {
            // 列出之後金鑰可能已被鎖定或撤銷：以鎖內讀到的狀態為準，不把它改回 Active。
            if (await repository.GetAsync(keyId, cancel) is not { IsCalculable: true } baseline)
                return false;

            baseline.ForgetPausesBefore(since);
            var statistics = RequestRateStatistics.Of(buckets, since, until, baseline.WasPausedDuring);
            if (statistics is not null)
                baseline.Recalculate(statistics.Average, statistics.P95, now);

            await repository.SaveChangesAsync(cancel);

            return statistics is not null;
        }
    }
}
