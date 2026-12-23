using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RabbitMQ.Client;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>ADR-032 §2–3: publishing, ordering, dead-lettering and the broker round trip.</summary>
[Collection(MessagingTestGroup.Name)]
public class OutboxRelayTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-relay";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task Publish_Succeeds_MarksRowsProcessedInSequenceOrder()
    {
        var keyId = await SeedTwoEventsAsync();
        var probe = new PublishProbe();
        using var handle = Bus.ConnectPublishObserver(probe);

        var published = await RelayAsync();

        published.Should().Be(2);
        probe.Published.Should().Equal("KeyRevoked", "KeyLeakNotificationRequested");
        (await RowsAsync(keyId)).Should().OnlyContain(m => m.ProcessedAt != null && m.Attempts == 0);
        (await RelayAsync()).Should().Be(0, "processed rows are not published twice");
    }

    [Fact]
    public async Task Publish_Fails_StopsTheBatchThenDeadLettersAfterFiveAttempts()
    {
        var keyId = await SeedTwoEventsAsync();
        var probe = new PublishProbe { FailOn = "KeyRevoked" };
        using var handle = Bus.ConnectPublishObserver(probe);

        var clock = new ManualTimeProvider();
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            (await RelayAsync(clock)).Should().Be(0);

            var rows = await RowsAsync(keyId);
            rows[0].Attempts.Should().Be(attempt);
            rows[0].LastError.Should().Contain(PublishProbe.FailureMessage);
            rows[0].DeadLetteredAt.Should().BeNull();
            rows[1].ProcessedAt.Should().BeNull("a later event must not overtake a failing one");
            clock.Advance(TimeSpan.FromMinutes(5));
        }

        await RelayAsync(clock);
        (await RowsAsync(keyId))[0].DeadLetteredAt.Should().NotBeNull();

        (await RelayAsync(clock)).Should().Be(1, "a dead-lettered row no longer blocks the queue");
        var after = await RowsAsync(keyId);
        after[0].Attempts.Should().Be(5);
        after[0].ProcessedAt.Should().BeNull();
        after[1].ProcessedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Publish_PayloadOverTheLimit_DeadLettersAtOnceAndLetsLaterEventsThrough()
    {
        var keyId = await SeedTwoEventsAsync();
        await SetPayloadAsync((await RowsAsync(keyId))[0].EventId, 8 * 1024 * 1024 + 1);
        var probe = new PublishProbe();
        using var handle = Bus.ConnectPublishObserver(probe);

        (await RelayAsync()).Should().Be(1);

        var rows = await RowsAsync(keyId);
        rows[0].DeadLetteredAt.Should().NotBeNull();
        rows[0].NextAttemptAt.Should().BeNull("an oversized payload never becomes publishable");
        rows[0].LastError.Should().Contain("exceeds");
        rows[1].ProcessedAt.Should().NotBeNull();
        probe.Published.Should().Equal("KeyLeakNotificationRequested");
    }

    [Fact]
    public async Task DeadLetterRetry_PublishesEachRowOnItsOwn()
    {
        var keyId = await SeedTwoEventsAsync();
        var clock = new ManualTimeProvider();
        await DeadLetterAsync(keyId, clock.GetUtcNow());
        var probe = new PublishProbe { FailOn = "KeyRevoked" };
        using var handle = Bus.ConnectPublishObserver(probe);

        (await RetryDeadLettersAsync(clock)).Should().Be(1);

        var rows = await RowsAsync(keyId);
        rows[0].ProcessedAt.Should().BeNull();
        rows[0].Attempts.Should().Be(OutboxRelay.MaxAttempts + 1);
        rows[0].LastError.Should().Contain(PublishProbe.FailureMessage);
        rows[1].ProcessedAt.Should().NotBeNull("one failing row must not hold the others back");
    }

    [Fact]
    public async Task DeadLetterRetry_AfterSevenDays_GivesUpOnce()
    {
        var keyId = await SeedTwoEventsAsync();
        var clock = new ManualTimeProvider();
        await DeadLetterAsync(keyId, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromDays(7));
        var probe = new PublishProbe();
        using var handle = Bus.ConnectPublishObserver(probe);

        (await RetryDeadLettersAsync(clock)).Should().Be(0);
        (await RetryDeadLettersAsync(clock)).Should().Be(0);

        probe.Published.Should().BeEmpty();
        (await RowsAsync(keyId)).Should().OnlyContain(m =>
            m.ProcessedAt == null && m.LastError == OutboxRelay.AbandonedPrefix + "broker refused");
    }

    [Fact]
    public async Task DeadLetterRetry_LeavesOversizedPayloadsAlone()
    {
        var keyId = await SeedTwoEventsAsync(onlyRevoke: true);
        await SetPayloadAsync((await RowsAsync(keyId))[0].EventId, OutboxRelay.MaxPayloadBytes + 1);
        await RelayAsync();
        var probe = new PublishProbe();
        using var handle = Bus.ConnectPublishObserver(probe);

        (await RetryDeadLettersAsync()).Should().Be(0);

        probe.Published.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, new[] { 2000, 10000, 30000, 60000 })]
    [InlineData("00:00:00.050", new[] { 50, 50, 50, 50 })]
    public void ConsumerRetry_BacksOffUnlessAFixedIntervalIsConfigured(string? configured, int[] milliseconds)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["RabbitMq:ConsumerRetryInterval"] = configured })
            .Build();

        MessagingModule.ConsumerRetryIntervals(configuration)
            .Should().Equal(milliseconds.Select(ms => TimeSpan.FromMilliseconds(ms)));
    }

    private async Task DeadLetterAsync(Guid keyId, DateTimeOffset at)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
            .Where(m => m.AggregateId == keyId.ToString())
            .ExecuteUpdateAsync(set => set
                .SetProperty(m => m.DeadLetteredAt, at)
                .SetProperty(m => m.Attempts, OutboxRelay.MaxAttempts)
                .SetProperty(m => m.LastError, "broker refused"));
    }

    private async Task<int> RetryDeadLettersAsync(TimeProvider? clock = null)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var relay = clock is null
            ? scope.ServiceProvider.GetRequiredService<OutboxRelay>()
            : ActivatorUtilities.CreateInstance<OutboxRelay>(scope.ServiceProvider, clock);

        return await relay.RetryDeadLettersAsync();
    }

    private async Task SetPayloadAsync(Guid eventId, int bytes)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        // jsonb 讀回時會在冒號後補一個空白。
        var payload = $$"""{"x":"{{new string('a', bytes - """{"x": ""}""".Length)}}"}""";
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
            .Where(m => m.EventId == eventId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Payload, payload));
    }

    [Fact]
    public async Task Publish_Fails_BacksOffExponentiallyAndHoldsTheQueue()
    {
        var keyId = await SeedTwoEventsAsync();
        var probe = new PublishProbe { FailOn = "KeyRevoked" };
        using var handle = Bus.ConnectPublishObserver(probe);
        var clock = new ManualTimeProvider();

        await RelayAsync(clock);
        var delays = new[] { 10, 20, 40, 80 };
        for (var attempt = 1; attempt <= delays.Length; attempt++)
        {
            var delay = TimeSpan.FromSeconds(delays[attempt - 1]);
            var head = (await RowsAsync(keyId))[0];
            head.Attempts.Should().Be(attempt);
            head.NextAttemptAt.Should().Be(clock.GetUtcNow() + delay);

            clock.Advance(delay - TimeSpan.FromMilliseconds(1));
            (await RelayAsync(clock)).Should().Be(0);
            var waiting = await RowsAsync(keyId);
            waiting[0].Attempts.Should().Be(attempt, "the head of the queue is not due yet");
            waiting[1].ProcessedAt.Should().BeNull("the whole round waits for the head");

            clock.Advance(TimeSpan.FromMilliseconds(1));
            await RelayAsync(clock);
        }

        (await RowsAsync(keyId))[0].DeadLetteredAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Relay_WhileAnotherInstanceHoldsTheLock_PublishesNothing()
    {
        var keyId = await SeedTwoEventsAsync();
        await using var other = new NpgsqlConnection(fixture.PostgresConnectionString);
        await other.OpenAsync();
        await using (var transaction = await other.BeginTransactionAsync())
        {
            await using var command = new NpgsqlCommand(
                $"SELECT pg_advisory_xact_lock({OutboxRelay.AdvisoryLockKey})", other, transaction);
            await command.ExecuteNonQueryAsync();

            // 逾時保護：Relay 若改成等鎖，這裡要紅而不是卡住。
            (await RelayAsync().WaitAsync(Timeout)).Should().Be(0);
            (await RowsAsync(keyId)).Should().OnlyContain(m => m.ProcessedAt == null && m.Attempts == 0);
        }

        (await RelayAsync()).Should().Be(2);
    }

    [Fact]
    public async Task RelayedEvent_ReachesAConsumerThroughRabbitMq()
    {
        var received = new TaskCompletionSource<DomainEventEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var consumerBus = await ConsumerBus.StartAsync(fixture, "relay-probe", context =>
        {
            if (context.Message.EventType == "KeyRevoked")
                received.TrySetResult(context.Message);
            return Task.CompletedTask;
        });
        var keyId = await SeedTwoEventsAsync();
        var row = (await RowsAsync(keyId))[0];

        await RelayAsync();

        var envelope = await received.Task.WaitAsync(Timeout);
        envelope.Should().BeEquivalentTo(OutboxRelay.ToEnvelope(row), options => options.Excluding(e => e.Payload));
        envelope.AggregateType.Should().Be("ApiKey");
        envelope.TenantId.Should().Be(TenantId);
        envelope.Version.Should().Be(row.Sequence);
        envelope.Actor.Should().Be(EventActor.System);
        envelope.Payload.GetProperty("keyId").GetGuid().Should().Be(keyId);
        envelope.Payload.GetProperty("revokedBy").GetProperty("type").GetString().Should().Be("System");
    }

    [Fact]
    public async Task RelayedEvent_IsRecordedByTheAuditConsumer()
    {
        await WaitForHealthyBusAsync();
        var keyId = await SeedTwoEventsAsync(onlyRevoke: true);
        var eventId = (await RowsAsync(keyId))[0].EventId;
        await RelayAsync();

        var deadline = DateTime.UtcNow + Timeout;
        while (!await IsRecordedAsync(eventId))
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the audit consumer should have recorded the event");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task EventWithoutTenant_EndsUpInTheAuditErrorQueue()
    {
        const string errorQueue = "audit-domain-event_error";
        await WaitForHealthyBusAsync();
        var keyId = await SeedTwoEventsAsync(onlyRevoke: true);
        var eventId = (await RowsAsync(keyId))[0].EventId;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
                .Where(m => m.EventId == eventId)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.TenantId, (string?)null));
        }

        await RelayAsync();

        await using var connection = await new ConnectionFactory { Uri = fixture.RabbitMqUri }.CreateConnectionAsync();
        var deadline = DateTime.UtcNow + Timeout;
        while (await MessageCountAsync(connection, errorQueue) == 0)
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the rejected event should be dead-lettered");
            await Task.Delay(100);
        }

        (await IsRecordedAsync(eventId)).Should().BeFalse();
    }

    private async Task<bool> IsRecordedAsync(Guid eventId)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditEntries
            .AnyAsync(e => e.EventId == eventId);
    }

    private async Task WaitForHealthyBusAsync()
    {
        var bus = fixture.Factory.Services.GetRequiredService<IBusControl>();
        var deadline = DateTime.UtcNow + Timeout;
        while (bus.CheckHealth().Status != BusHealthStatus.Healthy)
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the bus should be ready");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task FailingConsumer_IsTriedFiveTimesThenTheMessageMovesToTheErrorQueue()
    {
        const string queue = "poison-probe";
        var attempts = 0;
        await using var consumerBus = await ConsumerBus.StartAsync(fixture, queue, _ =>
        {
            Interlocked.Increment(ref attempts);
            throw new InvalidOperationException("poison");
        });
        await SeedTwoEventsAsync(onlyRevoke: true);

        await RelayAsync();

        await using var connection = await new ConnectionFactory { Uri = fixture.RabbitMqUri }.CreateConnectionAsync();
        var deadline = DateTime.UtcNow + Timeout;
        uint errorCount = 0;
        while (errorCount == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
            errorCount = await MessageCountAsync(connection, $"{queue}_error");
        }

        errorCount.Should().Be(1);
        attempts.Should().Be(5);
    }

    private static async Task<uint> MessageCountAsync(IConnection connection, string queue)
    {
        // 佇列尚未宣告時 passive declare 會關閉 channel，所以每次開新的。
        await using var channel = await connection.CreateChannelAsync();
        try
        {
            return (await channel.QueueDeclarePassiveAsync(queue)).MessageCount;
        }
        catch (RabbitMQ.Client.Exceptions.OperationInterruptedException)
        {
            return 0;
        }
    }

    private IBus Bus => fixture.Factory.Services.GetRequiredService<IBus>();

    /// <summary>Clears the outbox, then stores KeyRevoked (+ KeyLeakNotificationRequested) for a new key.</summary>
    private async Task<Guid> SeedTwoEventsAsync(bool onlyRevoke = false)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}", withPolicy: false);
        await db.SaveChangesAsync();
        await db.OutboxMessages.ExecuteDeleteAsync();

        key.Revoke("relay", new Actor(ActorType.System, "test", "test"));
        if (!onlyRevoke)
            key.NotifyLeakDetected();
        await db.SaveChangesAsync();

        return key.Id;
    }

    private async Task<int> RelayAsync(TimeProvider? clock = null)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var relay = clock is null
            ? scope.ServiceProvider.GetRequiredService<OutboxRelay>()
            : ActivatorUtilities.CreateInstance<OutboxRelay>(scope.ServiceProvider, clock);

        return await relay.RelayPendingAsync();
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        // 整秒起點：timestamptz 只存到微秒，避免讀回比對誤差。
        private DateTimeOffset _now = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private async Task<List<OutboxMessage>> RowsAsync(Guid keyId)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages.AsNoTracking()
            .Where(m => m.AggregateId == keyId.ToString())
            .OrderBy(m => m.Sequence)
            .ToListAsync();
    }

    /// <summary>A second bus with one receive endpoint, configured like the host's transport.</summary>
    private sealed class ConsumerBus(IBusControl bus) : IAsyncDisposable
    {
        public static async Task<ConsumerBus> StartAsync(
            MessagingFixture fixture, string queue, MessageHandler<DomainEventEnvelope> handler)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RabbitMq:Host"] = fixture.RabbitMqUri.ToString(),
                    ["RabbitMq:ConsumerRetryInterval"] = "00:00:00.050"
                })
                .Build();
            var bus = MassTransit.Bus.Factory.CreateUsingRabbitMq(cfg =>
            {
                cfg.UseDomainEventTransport(configuration);
                cfg.ReceiveEndpoint(queue, endpoint => endpoint.Handler(handler));
            });
            using var startTimeout = new CancellationTokenSource(Timeout);
            await bus.StartAsync(startTimeout.Token);

            return new ConsumerBus(bus);
        }

        public async ValueTask DisposeAsync() => await bus.StopAsync();
    }

    private sealed class PublishProbe : IPublishObserver
    {
        public const string FailureMessage = "broker refused";

        public string? FailOn { get; init; }
        public List<string> Published { get; } = [];

        public Task PrePublish<T>(PublishContext<T> context) where T : class
        {
            if (context.Message is DomainEventEnvelope envelope && envelope.EventType == FailOn)
                throw new InvalidOperationException(FailureMessage);

            return Task.CompletedTask;
        }

        public Task PostPublish<T>(PublishContext<T> context) where T : class
        {
            if (context.Message is DomainEventEnvelope envelope)
                Published.Add(envelope.EventType);

            return Task.CompletedTask;
        }

        public Task PublishFault<T>(PublishContext<T> context, Exception exception) where T : class =>
            Task.CompletedTask;
    }
}
