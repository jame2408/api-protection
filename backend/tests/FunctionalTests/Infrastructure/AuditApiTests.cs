using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Audit.ProcessAuditExports;
using ApiKeyManagement.FunctionalTests.Messaging;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Audit endpoint cases that no .feature scenario exercises.</summary>
[Collection(MessagingTestGroup.Name)]
public class AuditApiTests(MessagingFixture fixture)
{
    private const string Logs = "/api/v1/tenants/tenant-api/audit-logs";

    [Fact]
    public async Task Search_ByAConsumer_IsForbidden()
    {
        using var client = CreateClient(TestTokenFactory.CreateConsumerToken(tenantId: "tenant-api"));

        using var response = await client.GetAsync(Logs);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Search_FiltersByActorResourceAndUpperTimeBound()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var resourceId = Guid.NewGuid().ToString();
        var now = new DateTimeOffset(2030, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var wanted = Entry(tenantId, "admin-1", resourceId, now);
        await SaveAsync(
            wanted,
            Entry(tenantId, "admin-2", resourceId, now),
            Entry(tenantId, "admin-1", Guid.NewGuid().ToString(), now),
            Entry(tenantId, "admin-1", resourceId, now.AddDays(1)));
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        using var response = await client.GetAsync(
            $"/api/v1/tenants/{tenantId}/audit-logs?actor=admin-1&resourceId={resourceId}"
            + "&timeTo=2030-06-01T12:00:00Z");

        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("eventId").GetGuid())
            .Should().Equal(wanted.EventId);
    }

    [Theory]
    [InlineData("?action=KEY_DESTROYED", "VALIDATION_ERROR:unknown_action")]
    [InlineData("?pageSize=0", "VALIDATION_ERROR:page_size_too_small")]
    [InlineData("?cursor=not-base64!", "VALIDATION_ERROR:cursor_invalid")]
    // base64url("[]") 與 base64url("{}")：解得開但不是游標。
    [InlineData("?cursor=W10", "VALIDATION_ERROR:cursor_invalid")]
    [InlineData("?cursor=e30", "VALIDATION_ERROR:cursor_invalid")]
    public async Task Search_WithAnInvalidParameter_IsRejected(string queryString, string errorCode)
    {
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        using var response = await client.GetAsync(Logs + queryString);

        ProblemAssertions.RequireProblem(
            response, await response.Content.ReadAsStringAsync(), HttpStatusCode.BadRequest, errorCode);
    }

    [Fact]
    public async Task Search_OnTheLastPage_HasNoCursor()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var now = DateTimeOffset.UnixEpoch;
        await SaveAsync(Entry(tenantId, "a", "r", now), Entry(tenantId, "a", "r", now));
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        using var response = await client.GetAsync($"/api/v1/tenants/{tenantId}/audit-logs?pageSize=2");

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var pagination = body.RootElement.GetProperty("pagination");
        pagination.GetProperty("hasMore").GetBoolean().Should().BeFalse();
        pagination.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Theory]
    [InlineData(null, "2030-01-02T00:00:00Z", "JSON", "VALIDATION_ERROR:time_range_required")]
    [InlineData("2030-01-01T00:00:00Z", null, "JSON", "VALIDATION_ERROR:time_range_required")]
    [InlineData("2030-01-02T00:00:00Z", "2030-01-01T00:00:00Z", "JSON", "VALIDATION_ERROR:time_range_invalid")]
    [InlineData("2030-01-01T00:00:00Z", "2030-01-02T00:00:00Z", "XML", "VALIDATION_ERROR:format_unsupported")]
    [InlineData("2030-01-01T00:00:00Z", "2030-01-02T00:00:00Z", null, "VALIDATION_ERROR:format_unsupported")]
    public async Task Export_WithAnInvalidRequest_IsRejected(
        string? timeFrom, string? timeTo, string? format, string errorCode)
    {
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        using var response = await client.PostAsJsonAsync($"{Logs}/export", new { timeFrom, timeTo, format });

        ProblemAssertions.RequireProblem(
            response, await response.Content.ReadAsStringAsync(), HttpStatusCode.BadRequest, errorCode);
    }

    [Fact]
    public async Task Export_Csv_EscapesQuotesAndNeutralizesFormulas()
    {
        var csv = await ExportAsync("CSV", "=HYPERLINK(\"x\")", "say \"hi\", ok\nbye", "+1", "-1", "@cmd");

        csv.Should().Contain("\"'=HYPERLINK(\"\"x\"\")\"")
            .And.Contain("\"say \"\"hi\"\", ok\nbye\"")
            .And.Contain("\"'+1\"").And.Contain("\"'-1\"").And.Contain("\"'@cmd\"");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(ProcessAuditExportsHandler.PageSize)]
    [InlineData((2 * ProcessAuditExportsHandler.PageSize) + 1)]
    public async Task Export_OfAnyNumberOfPages_IsOneCompleteFileOldestFirst(int count)
    {
        string[] reasons = [.. Enumerable.Range(0, count).Select(i => $"r{i}")];

        using var json = JsonDocument.Parse(await ExportAsync("JSON", reasons));
        var csv = await ExportAsync("CSV", reasons);

        json.RootElement.EnumerateArray().Select(e => e.GetProperty("reason").GetString())
            .Should().Equal(reasons);
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(count + 1);
        lines[0].Should().StartWith("eventId,");
        lines.Skip(1).Zip(reasons).Should().NotContain(
            pair => !pair.First.Contains($"\"{pair.Second}\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Export_IsStoredInPiecesBelowTheLargeObjectThreshold_WithoutBreakingCharacters()
    {
        // 前綴長度逐筆不同，切點會落在代理對中間。
        string[] reasons = [.. Enumerable.Range(0, 60).Select(
            i => new string('a', i) + string.Concat(Enumerable.Repeat("😀", 1000)))];

        var csv = await ExportAsync("CSV", reasons);

        reasons.Should().OnlyContain(reason => csv.Contains($"\"{reason}\"", StringComparison.Ordinal));
        using var scope = fixture.Factory.Services.CreateScope();
        var pieces = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditExportChunks
            .Select(c => c.Content).ToListAsync();
        pieces.Should().NotBeEmpty().And.OnlyContain(piece =>
            piece.Length * sizeof(char) < 85_000 && Encoding.UTF8.GetByteCount(piece) < 85_000);
    }

    [Fact]
    public async Task Export_WithAMissingPiece_NeverLooksComplete()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var job = new AuditExportJob { Id = Guid.NewGuid(), TenantId = tenantId, RequestedBy = "admin" };
        job.Complete(Guid.NewGuid(), chunkCount: 2, DateTimeOffset.UtcNow);
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AuditExportJobs.Add(job);
            db.AuditExportChunks.Add(new AuditExportChunk { FileId = job.FileId!.Value, JobId = job.Id, Content = "[" });
            await db.SaveChangesAsync();
        }

        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());
        var download = () => client.GetStringAsync($"/api/v1/tenants/{tenantId}/audit-logs/exports/exp-{job.Id}");

        await download.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task Export_Json_HasTheSearchEntryShape()
    {
        using var document = JsonDocument.Parse(await ExportAsync("JSON", "=kept as is"));

        var entry = document.RootElement.EnumerateArray().Should().ContainSingle().Subject;
        entry.GetProperty("reason").GetString().Should().Be("=kept as is");
        entry.GetProperty("actor").GetProperty("id").GetString().Should().Be("admin-1");
    }

    [Fact]
    public async Task Export_AddsTheAgentLast_AndOnlyWhereThereWasOne()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var byAgent = Entry(tenantId, "admin-1", "r1", DateTimeOffset.UnixEpoch.AddYears(40), agent: "ai-assistant");
        var byHand = Entry(tenantId, "admin-1", "r2", DateTimeOffset.UnixEpoch.AddYears(40).AddSeconds(1));
        await SaveAsync(byAgent, byHand);

        var csv = await ExportOfAsync("CSV", tenantId);
        using var json = JsonDocument.Parse(await ExportOfAsync("JSON", tenantId));

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().EndWith(",snapshotBefore,snapshotAfter,actorAgent");
        lines[1].Should().EndWith(",\"ai-assistant\"");
        lines[2].Should().EndWith(",,");
        var actors = json.RootElement.EnumerateArray().Select(e => e.GetProperty("actor")).ToList();
        actors[0].GetProperty("agent").GetString().Should().Be("ai-assistant");
        actors[1].TryGetProperty("agent", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("exp-00000000-0000-0000-0000-000000000001")]
    [InlineData("not-an-export-id")]
    public async Task Export_Unknown_IsNotFound(string exportId)
    {
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        using var response = await client.GetAsync($"{Logs}/exports/{exportId}");

        ProblemAssertions.RequireProblem(
            response, await response.Content.ReadAsStringAsync(), HttpStatusCode.NotFound, "NOT_FOUND");
    }

    [Fact]
    public async Task Export_OfAnotherTenant_IsNotFound()
    {
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());
        var exportId = await RequestExportAsync(client, "tenant-owner", "JSON");

        using var response = await client.GetAsync($"{Logs}/exports/{exportId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Export_ThatWasGivenUp_ReportsFailedWithTheReason()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var job = new AuditExportJob { Id = Guid.NewGuid(), TenantId = tenantId, RequestedBy = "admin" };
        job.Fail("too many entries", DateTimeOffset.UnixEpoch);
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AuditExportJobs.Add(job);
            await db.SaveChangesAsync();
        }

        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());
        using var body = JsonDocument.Parse(await client.GetStringAsync(
            $"/api/v1/tenants/{tenantId}/audit-logs/exports/exp-{job.Id}"));

        body.RootElement.GetProperty("status").GetString().Should().Be("Failed");
        body.RootElement.GetProperty("failureReason").GetString().Should().Be("too many entries");
    }

    [Fact]
    public async Task Export_BeyondThreeUnfinishedJobs_IsRefusedPerTenant()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostExportAsync(client, tenantId)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Accepted).Should().Be(3);
        foreach (var refused in responses.Where(r => r.StatusCode != HttpStatusCode.Accepted))
        {
            ProblemAssertions.RequireProblem(
                refused, await refused.Content.ReadAsStringAsync(), HttpStatusCode.Conflict, "EXPORT_LIMIT_EXCEEDED");
        }

        using var otherTenant = await PostExportAsync(client, $"tenant-{Guid.NewGuid():N}");
        otherTenant.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task Export_ContentIsDroppedAfterSevenDays()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var now = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().ToUniversalTime();
        var old = Completed(tenantId, now.AddDays(-8));
        var recent = Completed(tenantId, now.AddDays(-6));
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AuditExportJobs.AddRange(old, recent);
            db.AuditExportChunks.AddRange(
                new AuditExportChunk { FileId = old.FileId!.Value, JobId = old.Id, Content = "[]" },
                new AuditExportChunk { FileId = recent.FileId!.Value, JobId = recent.Id, Content = "[]" },
                // 行程中斷時留下、不屬於結果的檔案。
                new AuditExportChunk { FileId = Guid.NewGuid(), JobId = recent.Id, Content = "[" });
            await db.SaveChangesAsync();

            await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();

            var stored = await db.AuditExportJobs.AsNoTracking().Where(j => j.TenantId == tenantId).ToListAsync();
            stored.Single(j => j.Id == old.Id).Status.Should().Be(AuditExportStatus.Expired);
            stored.Single(j => j.Id == recent.Id).Status.Should().Be(AuditExportStatus.Completed);
            (await db.AuditExportChunks.Where(c => c.JobId == old.Id || c.JobId == recent.Id)
                .Select(c => c.JobId).ToListAsync()).Should().Equal(recent.Id);
        }

        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());
        using var body = JsonDocument.Parse(await client.GetStringAsync(
            $"/api/v1/tenants/{tenantId}/audit-logs/exports/exp-{old.Id}"));

        body.RootElement.GetProperty("status").GetString().Should().Be("Expired");
        body.RootElement.TryGetProperty("estimatedCompletionAt", out _).Should().BeFalse();
    }

    private static AuditExportJob Completed(string tenantId, DateTimeOffset at)
    {
        var job = new AuditExportJob
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            RequestedBy = "admin",
            CreatedAt = at
        };
        job.Complete(Guid.NewGuid(), chunkCount: 1, at);

        return job;
    }

    private static Task<HttpResponseMessage> PostExportAsync(HttpClient client, string tenantId, string format = "JSON")
        => client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/audit-logs/export",
            new { timeFrom = "2000-01-01T00:00:00Z", timeTo = "2100-01-01T00:00:00Z", format });

    private static async Task<string> RequestExportAsync(HttpClient client, string tenantId, string format)
    {
        using var response = await PostExportAsync(client, tenantId, format);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        return body.RootElement.GetProperty("exportId").GetString()!;
    }

    private async Task<string> ExportAsync(string format, params string[] reasons)
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        await SaveAsync([.. reasons.Select((reason, i) =>
            Entry(tenantId, "admin-1", "r", DateTimeOffset.UnixEpoch.AddYears(40).AddSeconds(i), reason))]);

        return await ExportOfAsync(format, tenantId);
    }

    private async Task<string> ExportOfAsync(string format, string tenantId)
    {
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());
        var exportId = await RequestExportAsync(client, tenantId, format);
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var processed = await scope.ServiceProvider.GetRequiredService<IProcessAuditExportsHandler>()
                .HandleAsync();
            processed.IsSuccess.Should().BeTrue();
        }

        return await client.GetStringAsync($"/api/v1/tenants/{tenantId}/audit-logs/exports/{exportId}");
    }

    private static AuditEntry Entry(string tenantId, string actorId, string resourceId, DateTimeOffset at, string? reason = null, string? agent = null) => new()
    {
        EventId = Guid.NewGuid(),
        TenantId = tenantId,
        ActorType = "User",
        ActorId = actorId,
        ActorName = actorId,
        ActorAgent = agent,
        Action = AuditActions.KeyRevoked,
        ResourceType = "ApiKey",
        ResourceId = resourceId,
        Reason = reason,
        OccurredAt = at,
        CorrelationId = Guid.NewGuid(),
    };

    private async Task SaveAsync(params AuditEntry[] entries)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AuditEntries.AddRange(entries);
        await db.SaveChangesAsync();
    }

    private HttpClient CreateClient(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }
}
