using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>How long audit entries, closed alerts and export jobs are kept.</summary>
[Collection(MessagingTestGroup.Name)]
public class AuditRetentionTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Url = "/api/v1/admin/settings";

    // 單列設定是整個測試資料庫共用的。
    public Task InitializeAsync()
        => WithDbAsync((db, _) => db.Database.ExecuteSqlRawAsync("""DELETE FROM "PlatformSettings" """));

    public Task DisposeAsync() => InitializeAsync();

    [Fact]
    public async Task Settings_KeepAuditEntriesThreeYearsAndSecurityEventsHalfAYearByDefault()
    {
        using var admin = Client();

        var settings = await admin.GetFromJsonAsync<JsonElement>(Url);

        settings.GetProperty("auditRetentionDays").GetInt32().Should().Be(1095);
        settings.GetProperty("securityEventRetentionDays").GetInt32().Should().Be(185);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(364)]
    [InlineData(3651)]
    public async Task Settings_RejectAMissingOrOutOfRangeAuditRetention(int? days)
    {
        using var admin = Client();
        var body = Body("0", days ?? 0, confirm: true);
        if (days is null)
            body.Remove("auditRetentionDays");

        using var response = await admin.PutAsJsonAsync(Url, body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(response)).GetProperty("errorCode").GetString().Should().Be("VALIDATION_ERROR:settings_invalid");
    }

    [Fact]
    public async Task Settings_ShorteningTheAuditRetentionNeedsConfirmation_AndSaysWhatWillBeDeleted()
    {
        using var admin = Client();
        await SeedEntriesAsync(ageInDays: 500, count: 3);
        using var longer = await admin.PutAsJsonAsync(Url, Body("0", 3650));
        longer.StatusCode.Should().Be(HttpStatusCode.OK, "keeping longer deletes nothing");
        var version = (await Json(longer)).GetProperty("version").GetString()!;

        using var refused = await admin.PutAsJsonAsync(Url, Body(version, 365));

        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await Json(refused);
        problem.GetProperty("errorCode").GetString().Should().Be("AUDIT_RETENTION_SHORTENED");
        problem.GetProperty("affectedAuditEntries").GetInt32().Should().BeGreaterThanOrEqualTo(3);
        problem.GetProperty("affectedAuditEntriesCapped").GetBoolean().Should().BeFalse();
        (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("auditRetentionDays").GetInt32()
            .Should().Be(3650);

        using var confirmed = await admin.PutAsJsonAsync(Url, Body(version, 365, confirm: true));

        confirmed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(confirmed)).GetProperty("auditRetentionDays").GetInt32().Should().Be(365);
    }

    [Fact]
    public async Task Purge_RemovesEntriesPastTheConfiguredRetention_WithOneRecordADay()
    {
        using var admin = Client();
        using (var saved = await admin.PutAsJsonAsync(Url, Body("0", 400, confirm: true)))
            saved.StatusCode.Should().Be(HttpStatusCode.OK);
        var expired = await SeedEntriesAsync(ageInDays: 402, count: 2);
        var kept = await SeedEntriesAsync(ageInDays: 398, count: 2);
        var before = await PurgeRecordsAsync();

        await PurgeAsync();
        await PurgeAsync();

        await WithDbAsync(async (db, _) =>
        {
            var seeded = expired.Concat(kept).ToList();
            var remaining = await db.AuditEntries.Where(e => seeded.Contains(e.EventId))
                .Select(e => e.EventId).ToListAsync();
            remaining.Should().BeEquivalentTo(kept);
        });
        (await PurgeRecordsAsync()).Should().Be(before + 1);
    }

    [Fact]
    public async Task Purge_RemovesOldResolvedKeyAlertsAndFinishedExportJobs()
    {
        var tenantId = "tenant-" + Guid.NewGuid().ToString("N");
        var resolvedLongAgo = Guid.Empty;
        var resolvedRecently = Guid.Empty;
        var open = Guid.Empty;
        var oldJob = Guid.NewGuid();
        var recentJob = Guid.NewGuid();
        var runningJob = Guid.NewGuid();
        await WithDbAsync(async (db, clock) =>
        {
            var now = clock.GetUtcNow().ToUniversalTime();
            var alerts = new[] { now.AddDays(-186), now.AddDays(-184), (DateTimeOffset?)null }.Select(resolvedAt =>
            {
                var alert = SecurityAlert.Raise(
                    tenantId, Guid.NewGuid(), Guid.NewGuid(), Severity.High,
                    new AlertDetails("RequestRate", 1, 2, TimeSpan.FromMinutes(5)), now.AddDays(-300));
                if (resolvedAt is { } at)
                    alert.Resolve("admin", "done", at).IsSuccess.Should().BeTrue();
                return alert;
            }).ToList();
            db.SecurityAlerts.AddRange(alerts);
            await db.SaveChangesAsync();
            (resolvedLongAgo, resolvedRecently, open) = (alerts[0].Id, alerts[1].Id, alerts[2].Id);
            foreach (var (id, age, jobStatus) in new[]
            {
                (oldJob, 186, "Expired"), (recentJob, 184, "Expired"), (runningJob, 186, "Processing")
            })
            {
                await db.Database.ExecuteSqlAsync(
                    $"""
                     INSERT INTO "AuditExportJobs" ("Id", "TenantId", "TimeFrom", "TimeTo", "Format", "Status",
                         "RequestedBy", "CreatedAt", "FailedAttempts", "FileId")
                     VALUES ({id}, {tenantId}, {now}, {now}, 'Csv', {jobStatus}, 'u', {now.AddDays(-age)}, 0,
                         {Guid.NewGuid()})
                     """);
            }
        });

        await PurgeAsync();

        await WithDbAsync(async (db, _) =>
        {
            (await db.SecurityAlerts.Where(a => a.TenantId == tenantId).Select(a => a.Id).ToListAsync())
                .Should().BeEquivalentTo([resolvedRecently, open]).And.NotContain(resolvedLongAgo);
            (await db.AuditExportJobs.Where(j => j.TenantId == tenantId).Select(j => j.Id).ToListAsync())
                .Should().BeEquivalentTo([recentJob, runningJob]);
            await db.AuditExportJobs.Where(j => j.TenantId == tenantId).ExecuteDeleteAsync();
            await db.SecurityAlerts.Where(a => a.TenantId == tenantId).ExecuteDeleteAsync();
        });
    }

    private async Task<List<Guid>> SeedEntriesAsync(int ageInDays, int count)
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
        await WithDbAsync(async (db, clock) =>
        {
            db.AuditEntries.AddRange(ids.Select(id => new AuditEntry
            {
                EventId = id,
                TenantId = "tenant-retention",
                ActorType = "System",
                ActorId = "system",
                ActorName = "system",
                Action = AuditActions.KeyCreated,
                ResourceType = "ApiKey",
                ResourceId = id.ToString(),
                OccurredAt = clock.GetUtcNow().ToUniversalTime().AddDays(-ageInDays),
                CorrelationId = id,
            }));
            await db.SaveChangesAsync();
        });
        return ids;
    }

    private async Task<int> PurgeRecordsAsync()
    {
        var count = 0;
        await WithDbAsync(async (db, _) =>
            count = await db.AuditEntries.CountAsync(e => e.Action == "AUDIT_PURGED"));
        return count;
    }

    private async Task PurgeAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();
    }

    private async Task WithDbAsync(Func<AppDbContext, TimeProvider, Task> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await action(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            scope.ServiceProvider.GetRequiredService<TimeProvider>());
    }

    private HttpClient Client()
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreatePlatformAdminToken());
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<JsonElement>();

    private static JsonObject Body(string version, int auditDays, bool confirm = false)
    {
        var body = new JsonObject
        {
            ["maxGracePeriodDays"] = 7,
            ["suspendedTenantBlocksKeys"] = true,
            ["securityEventRetentionDays"] = 185,
            ["auditRetentionDays"] = auditDays,
            ["managementRequestsPerMinute"] = 300,
            ["heavyOperationsPerMinute"] = 30,
            ["anonymousRequestsPerMinute"] = 60,
            ["maxKeyValidityDaysProduction"] = 365,
            ["maxKeyValidityDaysSandbox"] = 365,
            ["keyExpiryNoticeDays"] = 30,
            ["unusedKeyNoticeDays"] = 90,
            ["suspendUnusedKeys"] = false,
            ["version"] = version,
        };
        if (confirm)
            body["confirmAuditDeletion"] = true;
        return body;
    }
}
