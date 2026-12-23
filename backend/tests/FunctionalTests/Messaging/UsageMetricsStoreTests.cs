using ApiKeyManagement.Infrastructure.Telemetry;
using ApiKeyManagement.SharedKernel.Contracts;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

[Collection(MessagingTestGroup.Name)]
public class UsageMetricsStoreTests(MessagingFixture fixture)
{
    [Fact]
    public async Task Append_WithAnAttemptMissingItsSourceIp_KeepsTheWholeBatch()
    {
        var keyId = Guid.NewGuid();
        var now = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var store = fixture.Factory.Services.GetRequiredService<RedisUsageMetricsStore>();

        await store.AppendAsync(
        [
            new ValidationAttempt(keyId, "tenant-metrics", null!, now, Success: false),
            new ValidationAttempt(keyId, "tenant-metrics", "10.0.0.1", now, Success: true),
        ]);

        var samples = await store.GetSamplesAsync(keyId, now.AddMinutes(-1), now.AddMinutes(1));
        samples.Select(s => s.SourceIp).Should().BeEquivalentTo(string.Empty, "10.0.0.1");
    }
}
