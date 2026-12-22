using System.Text.Json;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class AuditSteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private DomainEventEnvelope _envelope = null!;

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

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"Audit 接收到該事件")]
    public async Task WhenAuditReceivesTheEvent()
    {
        var result = await DeliverAsync(_envelope);
        result.IsSuccess.Should().BeTrue();
    }

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"系統建立 AuditEntry：action 為 (\w+), resourceType 為 ""(.*)"", resourceId 為 ""(.*)""")]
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
            "expiresAt", "policyId");
    }

    [Then(@"tenantId 為 ""(.*)""")]
    public async Task ThenTenantIdIs(string tenantId)
    {
        (await SingleEntryAsync()).TenantId.Should().Be(tenantId);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task<DomainEventEnvelope> EnvelopeAsync(string eventType, Guid aggregateId)
    {
        var row = await Db.OutboxMessages.AsNoTracking()
            .Where(m => m.EventType == eventType && m.AggregateId == aggregateId.ToString())
            .OrderByDescending(m => m.Sequence)
            .FirstAsync();

        return OutboxRelay.ToEnvelope(row);
    }

    private Task<ApiKeyManagement.SharedKernel.Domain.Result<RecordAuditEntryResponse,
        ApiKeyManagement.SharedKernel.Domain.Failure>> DeliverAsync(DomainEventEnvelope envelope) =>
        _ctx.InScopedHandlerAsync<IRecordAuditEntryHandler,
            ApiKeyManagement.SharedKernel.Domain.Result<RecordAuditEntryResponse,
                ApiKeyManagement.SharedKernel.Domain.Failure>>(handler => handler.HandleAsync(envelope));

    private Task<AuditEntry> SingleEntryAsync() => Db.AuditEntries.AsNoTracking().SingleAsync();
}
