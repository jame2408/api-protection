using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.RetryLockDeadLetters;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Dead-lettered locks are retried every 30 seconds until they succeed.</summary>
[Collection(MessagingTestGroup.Name)]
public class LockDeadLetterRetryTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-dlq";

    [Fact]
    public async Task DueDeadLetter_IsRetriedUntilTheLockSucceeds()
    {
        var now = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var faults = fixture.Factory.Services.GetRequiredService<KeyLockFaults>();
        var keyId = await SeedKeyAsync();
        var deadLetterId = await SeedDeadLetterAsync(keyId, now.AddSeconds(-31));
        faults.Fail(keyId);

        await RetryAsync();

        var failed = await ReadAsync(deadLetterId);
        failed.CompletedAt.Should().BeNull();
        failed.LastAttemptAt.Should().Be(now);

        // 剛試過的不到期。
        await RetryAsync();
        faults.FailedCalls(keyId).Should().Be(1);

        faults.Recover(keyId);
        await AgeAsync(deadLetterId, now.AddSeconds(-30));
        await RetryAsync();

        (await ReadAsync(deadLetterId)).CompletedAt.Should().Be(now);
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId)).Status.Should().Be(ApiKeyStatus.Locked);
    }

    [Fact]
    public void RetryDelays_BackOffExponentially()
    {
        var options = new DetectionOptions();

        Enumerable.Range(1, options.LockRetries).Select(options.DelayBeforeRetry)
            .Should().Equal(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4));
    }

    private async Task<Guid> SeedKeyAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}");
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return key.Id;
    }

    private async Task<Guid> SeedDeadLetterAsync(Guid keyId, DateTimeOffset attemptedAt)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var deadLetter = LockRequestDeadLetter.From(
            new KeyLockRequest(
                TenantId, keyId, "rule", "High", "reason", attemptedAt.ToUniversalTime(),
                JsonSerializer.SerializeToElement(new { actual = 65 })),
            attemptedAt.ToUniversalTime());
        db.LockRequestDeadLetters.Add(deadLetter);
        await db.SaveChangesAsync();

        return deadLetter.Id;
    }

    private async Task RetryAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IRetryLockDeadLettersHandler>().HandleAsync();
        result.IsSuccess.Should().BeTrue();
    }

    private async Task<LockRequestDeadLetter> ReadAsync(Guid id)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .LockRequestDeadLetters.AsNoTracking().SingleAsync(d => d.Id == id);
    }

    private async Task AgeAsync(Guid id, DateTimeOffset attemptedAt)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var until = attemptedAt.ToUniversalTime();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .LockRequestDeadLetters.Where(d => d.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.LastAttemptAt, until));
    }
}
