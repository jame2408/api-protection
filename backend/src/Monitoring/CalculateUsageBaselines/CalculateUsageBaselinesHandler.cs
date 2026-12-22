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

        foreach (var baseline in await repository.GetCalculableAsync(now - UsageBaseline.ObservationPeriod, cancel))
        {
            var buckets = await repository.GetMinuteBucketsAsync(baseline.Id, since, until, cancel);
            baseline.ForgetPausesBefore(since);
            if (RequestRateStatistics.Of(buckets, since, until, baseline.WasPausedDuring) is not { } statistics)
                continue;

            baseline.Recalculate(statistics.Average, statistics.P95, now);
            calculated++;
        }

        await repository.SaveChangesAsync(cancel);
        await repository.DeleteMinuteBucketsBeforeAsync(since, cancel);

        return new CalculateUsageBaselinesResponse(calculated);
    }
}
