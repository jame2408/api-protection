using System.Text.Json;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class AuditSteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private const string PreviousRange = "192.168.0.0/24";
    private const string NewRange = "10.0.0.0/8";

    private DomainEventEnvelope _envelope = null!;
    private Result<RecordAuditEntryResponse, Failure> _result;
    private readonly List<Exception?> _rejections = [];

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    // -------------------------------------------------------------------------
    // Given — 事件由真正的 aggregate 產生 outbox 列，再經 Relay 的映射函式轉成信封
    // -------------------------------------------------------------------------

    [Given(@"Key Lifecycle 發布 KeyCreated 事件，keyId ""(.*)"", tenantId ""(.*)""")]
    public async Task GivenKeyCreatedPublished(string keyAlias, string tenantId)
    {
        _ctx.CurrentTenantId = tenantId;
        var key = _ctx.AddSeedKey(keyAlias);
        await Db.SaveChangesAsync();
        _envelope = await EnvelopeAsync("KeyCreated", key.Id);
    }

    [Given(@"Key Lifecycle 發布 KeyRevoked 事件，keyId ""(.*)"", previousStatus Active, reason ""(.*)""")]
    public async Task GivenKeyRevokedPublished(string keyAlias, string reason)
    {
        _ctx.CurrentTenantId = "tenant-A";
        var key = _ctx.AddSeedKey(keyAlias);
        await Db.SaveChangesAsync();
        key.Revoke(reason, new Actor(ActorType.User, "user-admin-001", "Ada"));
        await Db.SaveChangesAsync();
        _envelope = await EnvelopeAsync("KeyRevoked", key.Id);
    }

    [Given(@"Access Policy 發布 PolicyUpdated 事件，changedFields [""ipAllowlist""], 含 before 和 after")]
    public async Task GivenPolicyUpdatedPublished()
    {
        _ctx.CurrentTenantId = "tenant-A";
        var key = _ctx.AddSeedKey("key-A");
        await Db.SaveChangesAsync();
        var policy = await Db.AccessPolicies.SingleAsync(p => p.KeyId == key.Id);
        policy.UpdateIpAllowlist([CidrRange.Parse(PreviousRange).Value], DateTimeOffset.UtcNow);
        await Db.SaveChangesAsync();
        policy.UpdateIpAllowlist([CidrRange.Parse(NewRange).Value], DateTimeOffset.UtcNow);
        await Db.SaveChangesAsync();
        _envelope = await EnvelopeAsync("PolicyUpdated", policy.Id);
    }

    // Monitoring 尚未存在，這一筆只能手工組信封；payload 依 integration spec §6.3。
    [Given(@"Monitoring 發布 AnomalyDetected 事件，keyId ""(.*)"", ruleId ""(.*)""")]
    public void GivenAnomalyDetectedPublished(string keyAlias, string ruleId)
    {
        var keyId = Guid.NewGuid();
        var alertId = Guid.NewGuid();
        _ctx.SeededKeys[keyAlias] = keyId;
        _envelope = HandmadeEnvelope("AnomalyDetected", alertId.ToString(), "SecurityAlert", new
        {
            alertId,
            keyId,
            ruleId,
            ruleName = "High failure rate",
            severity = "High",
            details = new { metric = "AUTH_FAILURE_RATE", threshold = 50, actual = 80, window = "PT5M" },
        });
    }

    [Given(@"Audit 已存在 eventId ""(.*)"" 的 AuditEntry")]
    public async Task GivenEntryAlreadyRecorded(string eventAlias)
    {
        _envelope = HandmadeEnvelope(
            "KeyUnlocked", Guid.NewGuid().ToString(), "ApiKey", new { }, eventId: EventIdOf(eventAlias));
        (await DeliverAsync(_envelope)).Value.Recorded.Should().BeTrue();
    }

    [Given(@"收到一筆事件，tenantId 為空")]
    public void GivenEventWithoutTenant()
    {
        _envelope = HandmadeEnvelope(
            "KeyUnlocked", Guid.NewGuid().ToString(), "ApiKey", new { }, tenantId: string.Empty);
    }

    [Given(@"AuditEntry ""(.*)"" 已寫入")]
    public async Task GivenEntryWritten(string entryAlias)
    {
        _envelope = HandmadeEnvelope(
            "KeyUnlocked", Guid.NewGuid().ToString(), "ApiKey", new { }, eventId: EventIdOf(entryAlias));
        (await DeliverAsync(_envelope)).Value.Recorded.Should().BeTrue();
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"Audit 接收到該事件")]
    public async Task WhenAuditReceivesTheEvent()
    {
        var result = await DeliverAsync(_envelope);
        result.IsSuccess.Should().BeTrue();
    }

    [When(@"系統再次投遞 eventId ""(.*)"" 的事件")]
    public async Task WhenTheEventIsRedelivered(string eventAlias)
    {
        _envelope.EventId.Should().Be(EventIdOf(eventAlias));
        _result = await DeliverAsync(_envelope);
    }

    [When(@"Audit 嘗試處理該事件")]
    public async Task WhenAuditAttemptsTheEvent()
    {
        _result = await DeliverAsync(_envelope);
    }

    // WORM 有兩層：DbContext 擋 EF 追蹤的變更，資料庫 trigger 擋繞過 EF 的 SQL。
    [When(@"任何操作嘗試修改 ""(.*)"" 的內容")]
    public async Task WhenSomethingTriesToModify(string entryAlias)
    {
        var id = EventIdOf(entryAlias);
        _rejections.Add(await AttemptAsync(async db =>
        {
            var entry = await db.AuditEntries.SingleAsync(e => e.EventId == id);
            db.Entry(entry).Property(e => e.Reason).CurrentValue = "tampered";
            await db.SaveChangesAsync();
        }));
        _rejections.Add(await AttemptAsync(db => db.Database.ExecuteSqlAsync(
            $"""UPDATE "AuditEntries" SET "Reason" = 'tampered' WHERE "EventId" = {id}""")));
    }

    [When(@"任何操作嘗試刪除 ""(.*)""")]
    public async Task WhenSomethingTriesToDelete(string entryAlias)
    {
        var id = EventIdOf(entryAlias);
        _rejections.Add(await AttemptAsync(async db =>
        {
            db.AuditEntries.Remove(await db.AuditEntries.SingleAsync(e => e.EventId == id));
            await db.SaveChangesAsync();
        }));
        _rejections.Add(await AttemptAsync(db => db.Database.ExecuteSqlAsync(
            $"""DELETE FROM "AuditEntries" WHERE "EventId" = {id}""")));
    }

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    // 進 DLQ 是傳輸層行為（Consumer 丟例外），端到端由 AuditConsumerTests 證明。
    [Then(@"寫入失敗，事件進入 DLQ 待人工處理")]
    public async Task ThenWriteFails()
    {
        _result.IsFailure.Should().BeTrue();
        _result.Error.Code.Should().Be("AUDIT_TENANT_ID_MISSING");
        (await Db.AuditEntries.CountAsync()).Should().Be(0);
    }

    [Then(@"操作被拒絕，錯誤原因為「(審計記錄.*)」")]
    public async Task ThenRejectedBecause(string reason)
    {
        _rejections.Should().HaveCount(2).And.OnlyContain(e => e != null && e.Message.Contains(reason));
        var entry = await SingleEntryAsync();
        entry.Reason.Should().BeNull();
    }

    [Then(@"不建立新的 AuditEntry，直接 ACK")]
    public async Task ThenNoNewEntryAndAcknowledged()
    {
        _result.IsSuccess.Should().BeTrue();
        _result.Value.Recorded.Should().BeFalse();
        (await Db.AuditEntries.CountAsync()).Should().Be(1);
    }

    [Then(@"系統建立 AuditEntry：action 為 (\w+), resourceType 為 ""([^""]*)"", resourceId 為 ""([^""]*)""")]
    public async Task ThenEntryIsCreatedFor(string action, string resourceType, string keyAlias)
    {
        var entry = await SingleEntryAsync();
        entry.Action.Should().Be(action);
        entry.ResourceType.Should().Be(resourceType);
        entry.ResourceId.Should().Be(_ctx.SeededKeys[keyAlias].ToString());
    }

    [Then(@"snapshotBefore 為 null，snapshotAfter 為完整金鑰屬性（不含 hash）")]
    public async Task ThenSnapshotIsTheFullKey()
    {
        var entry = await SingleEntryAsync();
        entry.SnapshotBefore.Should().BeNull();
        using var after = JsonDocument.Parse(entry.SnapshotAfter!);
        after.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "keyId", "consumerId", "tenantId", "name", "environment", "scopes", "keyPrefix",
            "expiresAt", "policyId", "grantId", "credentialType", "publicKeyThumbprint");
    }

    [Then(@"系統建立 AuditEntry：action 為 (\w+), resourceType 為 ""([^""]*)""")]
    public async Task ThenEntryIsCreatedForResourceType(string action, string resourceType)
    {
        var entry = await SingleEntryAsync();
        entry.Action.Should().Be(action);
        entry.ResourceType.Should().Be(resourceType);
    }

    [Then(@"snapshotBefore 和 snapshotAfter 分別反映修改前後的 ipAllowlist")]
    public async Task ThenSnapshotsReflectTheAllowlistChange()
    {
        var entry = await SingleEntryAsync();
        AllowlistOf(entry.SnapshotBefore).Should().Equal(PreviousRange);
        AllowlistOf(entry.SnapshotAfter).Should().Equal(NewRange);
    }

    [Then(@"snapshotBefore 為 null，snapshotAfter 包含偵測 details")]
    public async Task ThenSnapshotHoldsTheDetectionDetails()
    {
        var entry = await SingleEntryAsync();
        entry.ResourceId.Should().Be(_ctx.SeededKeys["key-B"].ToString());
        entry.SnapshotBefore.Should().BeNull();
        using var after = JsonDocument.Parse(entry.SnapshotAfter!);
        after.RootElement.GetProperty("metric").GetString().Should().Be("AUTH_FAILURE_RATE");
        after.RootElement.GetProperty("actual").GetInt32().Should().Be(80);
    }

    [Then(@"系統建立 AuditEntry：action 為 (\w+)")]
    public async Task ThenEntryIsCreatedWithAction(string action)
    {
        (await SingleEntryAsync()).Action.Should().Be(action);
    }

    [Then(@"snapshotBefore 為 \{ status: (\w+) \}，snapshotAfter 為 \{ status: (\w+) \}")]
    public async Task ThenSnapshotsRecordTheStatusChange(string before, string after)
    {
        var entry = await SingleEntryAsync();
        StatusOf(entry.SnapshotBefore).Should().Be(before);
        StatusOf(entry.SnapshotAfter).Should().Be(after);
    }

    [Then(@"reason 為「(.*)」")]
    public async Task ThenReasonIs(string reason)
    {
        (await SingleEntryAsync()).Reason.Should().Be(reason);
    }

    [Then(@"tenantId 為 ""(.*)""")]
    public async Task ThenTenantIdIs(string tenantId)
    {
        (await SingleEntryAsync()).TenantId.Should().Be(tenantId);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static DomainEventEnvelope HandmadeEnvelope(
        string eventType, string aggregateId, string aggregateType, object payload, string? tenantId = "tenant-A",
        Guid? eventId = null) => new(
        eventId ?? Guid.NewGuid(),
        eventType,
        aggregateId,
        aggregateType,
        tenantId,
        DateTimeOffset.UtcNow,
        Version: 1,
        CorrelationId: Guid.NewGuid(),
        CausationId: null,
        EventActor.System,
        EventContext.None,
        JsonSerializer.SerializeToElement(payload, JsonSerializerOptions.Web));

    // 場景以 "evt-123" 之類的代號指稱事件；實際 eventId 是 Guid。
    private static Guid EventIdOf(string alias) =>
        new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(alias))[..16]);

    private static string?[] AllowlistOf(string? snapshot)
    {
        using var document = JsonDocument.Parse(snapshot!);

        return document.RootElement.GetProperty("ipAllowlist").EnumerateArray()
            .Select(e => e.GetString()).ToArray();
    }

    private static string? StatusOf(string? snapshot)
    {
        using var document = JsonDocument.Parse(snapshot!);

        return document.RootElement.GetProperty("status").GetString();
    }

    private async Task<DomainEventEnvelope> EnvelopeAsync(string eventType, Guid aggregateId)
    {
        var row = await Db.OutboxMessages.AsNoTracking()
            .Where(m => m.EventType == eventType && m.AggregateId == aggregateId.ToString())
            .OrderByDescending(m => m.Sequence)
            .FirstAsync();

        return OutboxRelay.ToEnvelope(row);
    }

    private Task<Result<RecordAuditEntryResponse,
        Failure>> DeliverAsync(DomainEventEnvelope envelope) =>
        _ctx.InScopedHandlerAsync<IRecordAuditEntryHandler,
            Result<RecordAuditEntryResponse,
                Failure>>(handler => handler.HandleAsync(envelope));

    private async Task<Exception?> AttemptAsync(Func<AppDbContext, Task> operation)
    {
        using var scope = _ctx.ServiceScope!.ServiceProvider
            .GetRequiredService<IServiceScopeFactory>().CreateScope();
        try
        {
            await operation(scope.ServiceProvider.GetRequiredService<AppDbContext>());
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private Task<AuditEntry> SingleEntryAsync() => Db.AuditEntries.AsNoTracking().SingleAsync();
}
