using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Infrastructure.Persistence;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Storage behaviour of the audit trail that needs a real database.</summary>
[Collection(MessagingTestGroup.Name)]
public class AuditStorageTests(MessagingFixture fixture)
{
    [Fact]
    public async Task Append_OfAnEventRecordedMeanwhile_ReportsADuplicate()
    {
        var eventId = Guid.NewGuid();

        // 兩個消費者都通過存在性檢查後同時寫入的情境：後寫者撞主鍵。
        (await AppendAsync(eventId)).Should().BeTrue();
        (await AppendAsync(eventId)).Should().BeFalse();
    }

    [Fact]
    public async Task Truncate_IsRejectedByTheDatabase()
    {
        await AppendAsync(Guid.NewGuid());
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var truncate = () => db.Database.ExecuteSqlRawAsync("""TRUNCATE "AuditEntries" """);

        (await truncate.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Be("審計記錄不可刪除");
        (await db.AuditEntries.AnyAsync()).Should().BeTrue();
    }

    private async Task<bool> AppendAsync(Guid eventId)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<IAuditEntryRepository>().AppendAsync(new AuditEntry
        {
            EventId = eventId,
            TenantId = "tenant-storage",
            ActorType = "System",
            ActorId = "system",
            ActorName = "system",
            Action = AuditActions.KeyCreated,
            ResourceType = "ApiKey",
            ResourceId = Guid.NewGuid().ToString(),
            OccurredAt = DateTimeOffset.UtcNow,
            CorrelationId = Guid.NewGuid(),
        });
    }
}
