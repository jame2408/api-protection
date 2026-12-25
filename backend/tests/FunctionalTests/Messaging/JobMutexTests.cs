using ApiKeyManagement.Infrastructure.BackgroundJobs;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Several instances run the same schedule; each job runs on one of them at a time.</summary>
[Collection(MessagingTestGroup.Name)]
public class JobMutexTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AJobHeldElsewhere_IsSkippedUnlessItIsNotExclusive(bool exclusive)
    {
        var scopes = fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>();
        using var job = new CountingJob(scopes, exclusive);

        await using (var holder = scopes.CreateAsyncScope())
        {
            await using var held = await holder.ServiceProvider.GetRequiredService<IJobLock>()
                .TryAcquireAsync(CountingJob.Name, CancellationToken.None);
            held.Should().NotBeNull();

            await job.RunAsync();

            job.Runs.Should().Be(exclusive ? 0 : 1);
        }

        // 持有者放掉之後恢復執行，且自己的鎖不殘留到下一輪。
        await job.RunAsync();
        await job.RunAsync();

        job.Runs.Should().Be(exclusive ? 2 : 3);
    }

    private sealed class CountingJob(IServiceScopeFactory scopes, bool exclusive)
        : PollingBackgroundService(scopes, TimeSpan.FromHours(1), NullLogger.Instance)
    {
        public const string Name = "mutex probe";

        public int Runs { get; private set; }

        public Task RunAsync() => RunOnceAsync(CancellationToken.None);

        protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
            Name,
            _ =>
            {
                Runs++;
                return Task.CompletedTask;
            },
            cancel,
            exclusive);
    }
}
