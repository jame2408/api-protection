using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>I6 provider outcomes, and that a failed save cannot pass for a lock on retry.</summary>
[Collection(MessagingTestGroup.Name)]
public class KeyLockTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-lock";

    [Fact]
    public async Task Lock_ReportsWhetherAnythingIsLeftToDo()
    {
        var keyId = await SeedKeyAsync();

        (await LockAsync(keyId)).Should().Be(KeyLockOutcome.Locked);
        (await LockAsync(keyId)).Should().Be(KeyLockOutcome.AlreadyInactive);
        (await LockAsync(Guid.NewGuid())).Should().Be(KeyLockOutcome.KeyNotFound);
    }

    [Fact]
    public async Task FailedSave_LeavesNoTrackedStateBehind()
    {
        var keyId = await SeedKeyAsync();
        using var scope = fixture.Factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IApiKeyRepository>();
        var key = await repository.GetByIdAsync(keyId, TenantId);
        key!.Lock("rule", "reason", JsonSerializer.SerializeToElement(new { }));

        var save = () => repository.UpdateAsync(key, new CancellationToken(canceled: true));

        await save.Should().ThrowAsync<OperationCanceledException>();
        (await repository.GetByIdAsync(keyId, TenantId))!.Status.Should().Be(ApiKeyStatus.Active);
    }

    private async Task<Guid> SeedKeyAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}");
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return key.Id;
    }

    private async Task<KeyLockOutcome> LockAsync(Guid keyId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IKeyLockService>().LockAsync(new KeyLockRequest(
            TenantId, keyId, "rule", "High", "reason", DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(new { })));

        return result.Value;
    }
}
