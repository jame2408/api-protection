using System.Text.Json;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.TrackKeyLifecycle;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using FluentAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Event types and orderings the scenarios do not spell out.</summary>
public class TrackKeyLifecycleHandlerTests
{
    private static readonly Guid KeyId = Guid.NewGuid();

    private readonly FakeBaselines _baselines = new();

    [Theory]
    [InlineData("KeyExpired")]
    [InlineData("KeyGracePeriodExpired")]
    public async Task ExpiryEvents_ArchiveLikeRevocation(string eventType)
    {
        await HandleAsync("KeyCreated");

        await HandleAsync(eventType);

        _baselines.Stored!.Status.Should().Be(BaselineStatus.Archived);
    }

    [Theory]
    [InlineData("KeyLocked", BaselineStatus.Paused)]
    [InlineData("KeyRevoked", BaselineStatus.Archived)]
    [InlineData("KeyExpired", BaselineStatus.Archived)]
    [InlineData("KeyGracePeriodExpired", BaselineStatus.Archived)]
    public async Task TransitionAheadOfKeyCreated_IsKept(string eventType, BaselineStatus expected)
    {
        await HandleAsync(eventType);

        await HandleAsync("KeyCreated");

        _baselines.Stored!.Status.Should().Be(expected);
    }

    [Fact]
    public async Task UnlockWithoutABaseline_CreatesNone()
    {
        await HandleAsync("KeyUnlocked");

        _baselines.Stored.Should().BeNull();
    }

    [Fact]
    public async Task UnrelatedEvent_IsNotRecorded()
    {
        var result = await HandleAsync("PolicyCreated");

        result.Value.Applied.Should().BeFalse();
        _baselines.Processed.Should().BeEmpty();
    }

    [Fact]
    public async Task EventWithoutATenant_IsRejected()
    {
        var result = await HandleAsync("KeyCreated", tenantId: null);

        result.Error.Code.Should().Be(TrackKeyLifecycleFailureCodes.TenantIdMissing);
    }

    private Task<SharedKernel.Domain.Result<TrackKeyLifecycleResponse, SharedKernel.Domain.Failure>> HandleAsync(
        string eventType, string? tenantId = "tenant-A")
        => new TrackKeyLifecycleHandler(_baselines, TimeProvider.System).HandleAsync(new DomainEventEnvelope(
            Guid.NewGuid(), eventType, KeyId.ToString(), "ApiKey", tenantId, DateTimeOffset.UtcNow, 1,
            Guid.NewGuid(), null, EventActor.System, EventContext.None, JsonSerializer.SerializeToElement(new { })));

    private sealed class FakeBaselines : IUsageBaselineRepository
    {
        public UsageBaseline? Stored { get; private set; }

        public List<Guid> Processed { get; } = [];

        public Task<UsageBaseline?> GetAsync(Guid keyId, CancellationToken cancel = default)
            => Task.FromResult(Stored);

        public void Add(UsageBaseline baseline) => Stored = baseline;

        public Task<IReadOnlyList<UsageBaseline>> GetCalculableAsync(
            DateTimeOffset startedBy, CancellationToken cancel = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<UsageMinuteBucket>> GetMinuteBucketsAsync(
            Guid keyId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default)
            => throw new NotSupportedException();

        public Task DeleteMinuteBucketsBeforeAsync(DateTimeOffset before, CancellationToken cancel = default)
            => throw new NotSupportedException();

        public Task<bool> IsEventProcessedAsync(Guid eventId, CancellationToken cancel = default)
            => Task.FromResult(Processed.Contains(eventId));

        public void MarkEventProcessed(Guid eventId, DateTimeOffset at) => Processed.Add(eventId);

        public Task SaveChangesAsync(CancellationToken cancel = default) => Task.CompletedTask;
    }
}
