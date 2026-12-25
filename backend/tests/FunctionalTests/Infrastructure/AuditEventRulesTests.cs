using System.Text.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.AccessPolicy.Domain.Events;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Audit.Domain.Events;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.KeyLifecycle.Domain.Events;
using ApiKeyManagement.Monitoring.Domain.Events;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain.Events;
using ApiKeyManagement.TenantManagement.Domain.Events;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Rows of audit-compliance.md §3.2 that no .feature scenario exercises.</summary>
public class AuditEventRulesTests
{
    private static readonly Guid Key = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Other = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Actor Admin = new(ActorType.User, "admin", "Ada");

    private static readonly string[] Allowlist = ["10.0.0.0/8"];

    public static TheoryData<object, string, string?, string, string?> StatusEvents() => new()
    {
        {
            new KeyRotationInitiated(Guid.NewGuid(), Now, Key, Other, Now.AddHours(1)),
            "KEY_ROTATION_INITIATED", """{"status":"Active"}""",
            $$"""{"status":"Rotating","successorKeyId":"{{Other}}"}""", null
        },
        {
            new KeyGracePeriodExpired(Guid.NewGuid(), Now, Key, Other),
            "KEY_GRACE_PERIOD_EXPIRED", """{"status":"Rotating"}""", """{"status":"Revoked"}""", null
        },
        {
            new KeyExpired(Guid.NewGuid(), Now, Key, "Suspended"),
            "KEY_EXPIRED", """{"status":"Suspended"}""", """{"status":"Expired"}""", null
        },
        {
            new KeyLocked(Guid.NewGuid(), Now, Key, "rule-1", "anomaly", JsonSerializer.SerializeToElement(new { })),
            "KEY_LOCKED", """{"status":"Active"}""", """{"status":"Locked"}""", "anomaly"
        },
        {
            new KeyUnlocked(Guid.NewGuid(), Now, Key, Admin),
            "KEY_UNLOCKED", """{"status":"Locked"}""", """{"status":"Active"}""", null
        },
        {
            new KeySuspended(Guid.NewGuid(), Now, Key, Admin, "maintenance"),
            "KEY_SUSPENDED", """{"status":"Active"}""", """{"status":"Suspended"}""", "maintenance"
        },
        {
            new KeySuspended(Guid.NewGuid(), Now, Key, Admin, "maintenance", "Active", BySecurity: false),
            "KEY_SUSPENDED", """{"status":"Active"}""", """{"status":"Suspended","suspendedBySecurity":false}""",
            "maintenance"
        },
        {
            new KeySuspended(Guid.NewGuid(), Now, Key, Admin, "leak", "Suspended", BySecurity: true),
            "KEY_SUSPENDED", """{"status":"Suspended"}""", """{"status":"Suspended","suspendedBySecurity":true}""",
            "leak"
        },
        {
            new KeyResumed(Guid.NewGuid(), Now, Key, Admin),
            "KEY_RESUMED", """{"status":"Suspended"}""", """{"status":"Active"}""", null
        },
        {
            new PolicyCreated(Guid.NewGuid(), Now, Other, Key, ["10.0.0.0/8"], RateLimitConfig.SystemDefault()),
            "POLICY_CREATED", null,
            JsonSerializer.Serialize(
                new
                {
                    policyId = Other,
                    keyId = Key,
                    ipAllowlist = Allowlist,
                    rateLimitConfig = RateLimitConfig.SystemDefault()
                },
                JsonSerializerOptions.Web),
            null
        },
    };

    [Theory]
    [MemberData(nameof(StatusEvents))]
    public async Task Event_IsRecordedWithItsSnapshots(
        object domainEvent, string action, string? before, string after, string? reason)
    {
        var (result, entries) = await RecordAsync(domainEvent.GetType().Name, domainEvent);

        result.Value.Recorded.Should().BeTrue();
        var entry = entries.Should().ContainSingle().Subject;
        entry.Action.Should().Be(action);
        SameJson(entry.SnapshotBefore, before);
        SameJson(entry.SnapshotAfter, after);
        entry.Reason.Should().Be(reason);
    }

    // team-access.md 的事件：每一種都要有稽核對照，否則訊息會進 error queue。
    [Fact]
    public async Task EveryDomainEventType_IsMappedOrExplicitlyNotAudited()
    {
        var eventTypes = new[] { typeof(KeyExpired), typeof(PolicyCreated), typeof(TeamRegistered), typeof(TenantCreated),
                typeof(DetectionRuleCreated), typeof(AuditExportRequested) }
            .SelectMany(marker => marker.Assembly.GetTypes())
            .Where(type => typeof(IDomainEvent).IsAssignableFrom(type) && !type.IsInterface)
            .Select(type => type.Name);
        var handler = new RecordAuditEntryHandler(new InMemoryRepository());

        foreach (var eventType in eventTypes)
        {
            // 缺租戶的檢查在查到對照之後：回 UnknownEventType 就代表沒登記。
            var envelope = new DomainEventEnvelope(
                Guid.NewGuid(), eventType, Key.ToString(), "ApiKey", null, Now, 1, Guid.NewGuid(), null,
                EventActor.System, EventContext.None, JsonSerializer.SerializeToElement(new { }));

            var result = await handler.HandleAsync(envelope);

            if (result.IsFailure)
                result.Error.Code.Should().NotBe(RecordAuditEntryFailureCodes.UnknownEventType, eventType);
        }
    }

    [Theory]
    [InlineData("AccessRequested", "ACCESS_REQUESTED")]
    [InlineData("AccessApproved", "ACCESS_APPROVED")]
    [InlineData("AccessGrantRevoked", "ACCESS_GRANT_REVOKED")]
    [InlineData("TeamAdminsChanged", "TEAM_ADMINS_CHANGED")]
    public async Task TeamAccessEvents_AreRecordedFromTheirPayload(string eventType, string action)
    {
        var (_, entries) = await RecordAsync(
            eventType,
            new
            {
                grantId = Other,
                providerTeamId = Key,
                consumerTeamId = Other,
                scopes = Allowlist,
                justification = "why",
                reason = "why",
                previousAdminSubjects = Allowlist,
                adminSubjects = Allowlist
            });

        entries.Should().ContainSingle().Which.Action.Should().Be(action);
    }

    [Theory]
    [InlineData(
        "ScopeApproved", "SCOPE_APPROVED",
        """{"status":"Pending"}""", """{"status":"Approved","requiresSignature":false}""", null)]
    [InlineData("ScopeRejected", "SCOPE_REJECTED", """{"status":"Pending"}""", null, "why")]
    [InlineData(
        "ScopeOwnerChanged", "SCOPE_OWNER_CHANGED",
        """{"ownerTeamId":null}""", """{"ownerTeamId":"22222222-2222-2222-2222-222222222222"}""", null)]
    [InlineData(
        "ScopeSignatureRequirementChanged", "SCOPE_SIGNATURE_REQUIREMENT_CHANGED",
        """{"requiresSignature":false}""", """{"requiresSignature":true}""", null)]
    public async Task ScopeEvents_AreRecordedAgainstTheScope(
        string eventType, string action, string before, string? after, string? reason)
    {
        var (_, entries) = await RecordAsync(
            eventType,
            new
            {
                scope = "orders:read",
                reason = "why",
                previousOwnerTeamId = (Guid?)null,
                ownerTeamId = Other,
                required = true,
                requiresSignature = false,
            });

        var entry = entries.Should().ContainSingle().Subject;
        entry.Action.Should().Be(action);
        entry.ResourceType.Should().Be("Scope");
        entry.ResourceId.Should().Be("orders:read");
        SameJson(entry.SnapshotBefore, before);
        SameJson(entry.SnapshotAfter, after);
        entry.Reason.Should().Be(reason);
    }

    [Fact]
    public async Task ImpossibleTravel_KeepsTheWholePayloadAgainstTheKey()
    {
        var payload = new { alertId = Other, keyId = Key, locations = new[] { new { city = "Taipei" } } };

        var (_, entries) = await RecordAsync("ImpossibleTravelDetected", payload);

        var entry = entries.Should().ContainSingle().Subject;
        entry.Action.Should().Be("IMPOSSIBLE_TRAVEL_DETECTED");
        entry.ResourceType.Should().Be("ApiKey");
        entry.ResourceId.Should().Be(Key.ToString());
        entry.SnapshotBefore.Should().BeNull();
        SameJson(entry.SnapshotAfter, JsonSerializer.Serialize(payload));
    }

    [Fact]
    public async Task PlatformSettingsChanges_KeepOnlyTheSettings()
    {
        var (_, entries) = await RecordAsync("PlatformSettingsChanged", new
        {
            before = new
            {
                maxGracePeriodDays = 7,
                managementRequestsPerMinute = 300,
                heavyOperationsPerMinute = 30,
                anonymousRequestsPerMinute = 60,
                maxKeyValidityDaysProduction = 365,
                maxKeyValidityDaysSandbox = 30,
                keyExpiryNoticeDays = 14,
                unusedKeyNoticeDays = 0,
                suspendUnusedKeys = false,
                secret = "no"
            },
            after = new
            {
                maxGracePeriodDays = 30,
                managementRequestsPerMinute = 600,
                heavyOperationsPerMinute = 40,
                anonymousRequestsPerMinute = 90,
                maxKeyValidityDaysProduction = 90,
                maxKeyValidityDaysSandbox = 30,
                keyExpiryNoticeDays = 14,
                unusedKeyNoticeDays = 0,
                suspendUnusedKeys = true,
                secret = "no"
            },
        });

        var entry = entries.Should().ContainSingle().Subject;
        entry.Action.Should().Be("PLATFORM_SETTINGS_CHANGED");
        SameJson(entry.SnapshotBefore,
            """{"maxGracePeriodDays":7,"managementRequestsPerMinute":300,"heavyOperationsPerMinute":30,"anonymousRequestsPerMinute":60,"maxKeyValidityDaysProduction":365,"maxKeyValidityDaysSandbox":30,"keyExpiryNoticeDays":14,"unusedKeyNoticeDays":0,"suspendUnusedKeys":false}""");
        SameJson(entry.SnapshotAfter,
            """{"maxGracePeriodDays":30,"managementRequestsPerMinute":600,"heavyOperationsPerMinute":40,"anonymousRequestsPerMinute":90,"maxKeyValidityDaysProduction":90,"maxKeyValidityDaysSandbox":30,"keyExpiryNoticeDays":14,"unusedKeyNoticeDays":0,"suspendUnusedKeys":true}""");
    }

    [Fact]
    public async Task LeakNotificationRequest_IsAcknowledgedWithoutAnEntry()
    {
        var (result, entries) = await RecordAsync("KeyLeakNotificationRequested", new { keyId = Key });

        result.Value.Recorded.Should().BeFalse();
        entries.Should().BeEmpty();
    }

    [Fact]
    public async Task UnknownEventType_Fails()
    {
        var (result, entries) = await RecordAsync("SomethingNew", new { keyId = Key });

        result.Error.Code.Should().Be(RecordAuditEntryFailureCodes.UnknownEventType);
        entries.Should().BeEmpty();
    }

    private static void SameJson(string? actual, string? expected)
    {
        if (expected is null)
        {
            actual.Should().BeNull();
            return;
        }

        JsonNode.DeepEquals(JsonNode.Parse(actual!), JsonNode.Parse(expected))
            .Should().BeTrue("snapshot {0} should equal {1}", actual, expected);
    }

    private static async Task<(Result<RecordAuditEntryResponse, Failure> Result, List<AuditEntry> Entries)>
        RecordAsync(string eventType, object payload)
    {
        var repository = new InMemoryRepository();
        var envelope = new DomainEventEnvelope(
            Guid.NewGuid(), eventType, Key.ToString(), "ApiKey", "tenant-A", Now, 1, Guid.NewGuid(), null,
            EventActor.System, EventContext.None,
            JsonSerializer.SerializeToElement(payload, payload.GetType(), JsonSerializerOptions.Web));

        var result = await new RecordAuditEntryHandler(repository).HandleAsync(envelope);

        return (result, repository.Entries);
    }

    private sealed class InMemoryRepository : IAuditEntryRepository
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task<bool> ExistsAsync(Guid eventId, CancellationToken cancel = default)
            => Task.FromResult(Entries.Exists(e => e.EventId == eventId));

        public Task<AuditSearchResult> SearchAsync(
            AuditSearchCriteria criteria, CancellationToken cancel = default)
            => Task.FromResult(new AuditSearchResult(Entries, Entries.Count));

        public Task<int> CountUpToAsync(AuditFilter filter, int limit, CancellationToken cancel = default)
            => Task.FromResult(Math.Min(Entries.Count, limit));

        public Task<IReadOnlyList<AuditEntry>> ListAsync(
            AuditFilter filter, AuditCursor? after, int take, CancellationToken cancel = default)
            => Task.FromResult<IReadOnlyList<AuditEntry>>(Entries);

        public Task<bool> AppendAsync(AuditEntry entry, CancellationToken cancel = default)
        {
            Entries.Add(entry);
            return Task.FromResult(true);
        }
    }
}
