using System.Text.Json;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.TrackKeyLifecycle;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Events of one key are consumed in parallel; a real database decides who comes first.</summary>
[Collection(MessagingTestGroup.Name)]
public class UsageBaselineConcurrencyTests(MessagingFixture fixture)
{
    private const int Rounds = 20;

    [Fact]
    public async Task EventsOfANewKeyHandledAtOnce_AllApplyToOneBaseline()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var keyId = Guid.NewGuid();

            var applied = await Task.WhenAll(
                HandleAsync(Event(keyId, "KeyCreated", version: 1)),
                HandleAsync(Event(keyId, "KeyLocked", version: 2)),
                HandleAsync(Event(keyId, "KeyRevoked", version: 3)));

            applied.Should().AllBeEquivalentTo(true);
            (await ReadAsync(keyId)).Status.Should().Be(BaselineStatus.Archived);
        }
    }

    [Fact]
    public async Task OneEventDeliveredTwiceAtOnce_IsAppliedOnce()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var created = Event(Guid.NewGuid(), "KeyCreated", version: 1);

            var applied = await Task.WhenAll(HandleAsync(created), HandleAsync(created));

            applied.Should().BeEquivalentTo([true, false]);
        }
    }

    private static DomainEventEnvelope Event(Guid keyId, string eventType, long version) => new(
        Guid.NewGuid(), eventType, keyId.ToString(), "ApiKey", "tenant-parallel", DateTimeOffset.UtcNow, version,
        Guid.NewGuid(), null, EventActor.System, EventContext.None, JsonSerializer.SerializeToElement(new { }));

    private async Task<bool> HandleAsync(DomainEventEnvelope envelope)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ITrackKeyLifecycleHandler>()
            .HandleAsync(envelope);

        return result.Value.Applied;
    }

    private async Task<UsageBaseline> ReadAsync(Guid keyId)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .UsageBaselines.AsNoTracking().SingleAsync(b => b.Id == keyId);
    }
}
