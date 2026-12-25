using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.ExpireKey;
using ApiKeyManagement.KeyLifecycle.RevokeKey;
using ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>One key being written by someone else must not stop a batch over many keys.</summary>
[Collection(MessagingTestGroup.Name)]
public class ScanConflictTests(MessagingFixture fixture)
{
    private static readonly Actor Scanner = new(ActorType.System, "secret-scanner", "Secret Scanner");

    [Fact]
    public async Task ExpiryScan_SkipsTheContestedKeyAndExpiresTheRest()
    {
        var seeded = await SeedAsync(key => key.AddSeedKey(Alias(), expiresAt: DateTimeOffset.UtcNow.AddDays(-1)));
        using var scope = fixture.Factory.Services.CreateScope();
        var repository = Contending(scope, seeded, conflicts: 1);

        await new ExpireKeyScanHandler(repository, TimeProviderOf(scope)).HandleAsync();

        var statuses = await StatusesAsync(seeded);
        statuses[repository.Victim!.Value].Should().Be(ApiKeyStatus.Active, "the next round picks it up");
        statuses.Where(s => s.Key != repository.Victim).Should().HaveCount(2).And.OnlyContain(s => s.Value == ApiKeyStatus.Expired);
    }

    [Fact]
    public async Task GracePeriodScan_SkipsTheContestedKeyAndCompletesTheRest()
    {
        var seeded = await SeedAsync(SeedRotatingPastDeadline);
        using var scope = fixture.Factory.Services.CreateScope();
        var repository = Contending(scope, seeded, conflicts: 1);
        var handler = new CompleteGracePeriodScanHandler(
            repository, new CompleteGracePeriodHandler(repository, TimeProviderOf(scope)), TimeProviderOf(scope));

        await handler.HandleAsync();

        var statuses = await StatusesAsync(seeded);
        statuses[repository.Victim!.Value].Should().Be(ApiKeyStatus.Rotating, "the next round picks it up");
        statuses.Where(s => s.Key != repository.Victim).Should().HaveCount(2).And.OnlyContain(s => s.Value == ApiKeyStatus.Revoked);
    }

    [Fact]
    public async Task LeakedKeyRevocation_RetriesTheContestedKey()
    {
        var seeded = await SeedAsync(key => key.AddSeedKey(Alias()));
        using var scope = fixture.Factory.Services.CreateScope();
        var repository = Contending(scope, seeded, conflicts: 1);
        var handler = LeakedKeysHandler(scope, repository);

        var result = await handler.HandleAsync(new RevokeLeakedKeysCommand(seeded.Prefix, ApiKey: null, Scanner));

        result.Value.RevokedKeys.Select(k => k.KeyId).Should().BeEquivalentTo(seeded.KeyIds);
        (await StatusesAsync(seeded)).Values.Should().OnlyContain(s => s == ApiKeyStatus.Revoked);
        (await LeakNotificationsAsync(seeded)).Should().BeEquivalentTo(seeded.KeyIds.Select(id => id.ToString()));
    }

    [Fact]
    public async Task LeakedKeyRevocation_WhenOneKeyStaysContested_RevokesTheRestAndReportsTheConflict()
    {
        var seeded = await SeedAsync(key => key.AddSeedKey(Alias()));
        using var scope = fixture.Factory.Services.CreateScope();
        var repository = Contending(scope, seeded, conflicts: int.MaxValue);
        var handler = LeakedKeysHandler(scope, repository);

        var revoke = () => handler.HandleAsync(new RevokeLeakedKeysCommand(seeded.Prefix, ApiKey: null, Scanner));

        await revoke.Should().ThrowAsync<Exception>("the scanner has to report the key again");
        var statuses = await StatusesAsync(seeded);
        statuses[repository.Victim!.Value].Should().Be(ApiKeyStatus.Active);
        statuses.Where(s => s.Key != repository.Victim).Should().HaveCount(2).And.OnlyContain(s => s.Value == ApiKeyStatus.Revoked);
    }

    private static RevokeLeakedKeysHandler LeakedKeysHandler(IServiceScope scope, IApiKeyRepository repository)
        => new(
            repository,
            new RevokeKeyHandler(repository),
            scope.ServiceProvider.GetRequiredService<IApiKeyHasher>(),
            scope.ServiceProvider.GetRequiredService<INotificationSender>());

    private static string Alias() => $"key-{Guid.NewGuid():N}";

    private static ApiKey SeedRotatingPastDeadline(FunctionalTestContext ctx)
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var key = ctx.AddSeedKey(Alias(), status: ApiKeyStatus.Rotating);
        var successor = ctx.AddSeedKey(Alias());
        db.Entry(key).Property(k => k.SuccessorKeyId).CurrentValue = successor.Id;
        db.Entry(key).Property(k => k.GraceDeadline).CurrentValue = DateTimeOffset.UtcNow.AddDays(-1);
        db.Entry(successor).Property(k => k.PredecessorKeyId).CurrentValue = key.Id;

        return key;
    }

    /// <summary>Three keys of one fresh tenant, so they share a prefix.</summary>
    private async Task<Seeded> SeedAsync(Func<FunctionalTestContext, ApiKey> seed)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        // 前綴只取租戶的前四碼，要讓每次播種的前綴都不同。
        var ctx = new FunctionalTestContext
        {
            ServiceScope = scope,
            CurrentTenantId = $"{Guid.NewGuid():N}"
        };
        var keys = Enumerable.Range(0, 3).Select(_ => seed(ctx)).ToList();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return new Seeded([.. keys.Select(k => k.Id)], keys[0].KeyPrefix!);
    }

    private ContendedRepository Contending(IServiceScope scope, Seeded seeded, int conflicts)
        => new(
            scope.ServiceProvider.GetRequiredService<IApiKeyRepository>(),
            seeded.KeyIds,
            conflicts,
            async keyId =>
            {
                // 另一個寫入者：改寫同一列就會換掉並行權杖。
                using var other = fixture.Factory.Services.CreateScope();
                await other.ServiceProvider.GetRequiredService<AppDbContext>().Database
                    .ExecuteSqlAsync($"""UPDATE "ApiKeys" SET "Name" = "Name" WHERE "Id" = {keyId}""");
            });

    private static TimeProvider TimeProviderOf(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<TimeProvider>();

    private async Task<Dictionary<Guid, ApiKeyStatus>> StatusesAsync(Seeded seeded)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().ApiKeys
            .Where(k => seeded.KeyIds.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, k => k.Status);
    }

    private async Task<List<string>> LeakNotificationsAsync(Seeded seeded)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ids = seeded.KeyIds.Select(id => id.ToString()).ToList();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
            .Where(m => m.EventType == "KeyLeakNotificationRequested" && ids.Contains(m.AggregateId))
            .Select(m => m.AggregateId)
            .ToListAsync();
    }

    private sealed record Seeded(IReadOnlyList<Guid> KeyIds, string Prefix);

    /// <summary>Lets another writer in just before the first seeded key to be saved, for a number of attempts.</summary>
    private sealed class ContendedRepository(
        IApiKeyRepository inner, IReadOnlyList<Guid> targets, int conflicts, Func<Guid, Task> interfere)
        : IApiKeyRepository
    {
        private int _remaining = conflicts;

        public Guid? Victim { get; private set; }

        public async Task UpdateAsync(ApiKey apiKey, CancellationToken cancel = default)
        {
            if (targets.Contains(apiKey.Id))
                Victim ??= apiKey.Id;
            if (apiKey.Id == Victim && _remaining > 0)
            {
                _remaining--;
                await interfere(apiKey.Id);
            }

            await inner.UpdateAsync(apiKey, cancel);
        }

        public Task SaveAsync(ApiKey apiKey, CancellationToken cancel = default) => inner.SaveAsync(apiKey, cancel);

        public Task<T> InConsumerScopeAsync<T>(
            string tenantId, string consumerId, string environment, Func<Task<T>> action,
            CancellationToken cancel = default)
            => inner.InConsumerScopeAsync(tenantId, consumerId, environment, action, cancel);

        public Task LockGrantAsync(Guid grantId, CancellationToken cancel = default)
            => inner.LockGrantAsync(grantId, cancel);

        public Task<IReadOnlyList<ApiKey>> GetNonTerminalByGrantAsync(
            Guid grantId, string tenantId, CancellationToken cancel = default)
            => inner.GetNonTerminalByGrantAsync(grantId, tenantId, cancel);

        public Task<IReadOnlyList<string>> ListTenantsOfOtherHoldersAsync(
            string scope, string tenantId, string consumerId, CancellationToken cancel = default)
            => inner.ListTenantsOfOtherHoldersAsync(scope, tenantId, consumerId, cancel);

        public Task<IReadOnlyList<string>> ListTenantsOfBearerHoldersAsync(
            string scope, CancellationToken cancel = default)
            => inner.ListTenantsOfBearerHoldersAsync(scope, cancel);

        public Task<IReadOnlyList<string>> ListTenantsOfHoldersAsync(
            string scope, CancellationToken cancel = default)
            => inner.ListTenantsOfHoldersAsync(scope, cancel);

        public Task<bool> ExistsThumbprintAsync(
            string tenantId, string publicKeyThumbprint, CancellationToken cancel = default)
            => inner.ExistsThumbprintAsync(tenantId, publicKeyThumbprint, cancel);

        public Task<int> CountActiveAsync(
            string consumerId, string environment, string tenantId, CancellationToken cancel = default)
            => inner.CountActiveAsync(consumerId, environment, tenantId, cancel);

        public Task<bool> ExistsNameAsync(
            string name, string consumerId, string environment, string tenantId, CancellationToken cancel = default)
            => inner.ExistsNameAsync(name, consumerId, environment, tenantId, cancel);

        public Task<bool> ExistsRotatingAsync(
            string consumerId, string environment, string tenantId, CancellationToken cancel = default)
            => inner.ExistsRotatingAsync(consumerId, environment, tenantId, cancel);

        public Task<ApiKey?> GetByIdAsync(Guid keyId, string tenantId, CancellationToken cancel = default)
            => inner.GetByIdAsync(keyId, tenantId, cancel);

        public Task<IReadOnlyList<ApiKey>> GetNonTerminalByPrefixAsync(
            string keyPrefix, CancellationToken cancel = default)
            => inner.GetNonTerminalByPrefixAsync(keyPrefix, cancel);

        public Task<IReadOnlyList<string>> GetTenantIdsByPrefixAsync(
            string keyPrefix, CancellationToken cancel = default)
            => inner.GetTenantIdsByPrefixAsync(keyPrefix, cancel);

        public Task<IReadOnlyList<ApiKey>> GetGraceExpiredAsync(DateTimeOffset now, CancellationToken cancel = default)
            => inner.GetGraceExpiredAsync(now, cancel);

        public Task<IReadOnlyList<ApiKey>> GetExpiredNonTerminalAsync(
            DateTimeOffset now, CancellationToken cancel = default)
            => inner.GetExpiredNonTerminalAsync(now, cancel);

        public Task<ApiKey?> GetByKeyHashAsync(string keyHash, CancellationToken cancel = default)
            => inner.GetByKeyHashAsync(keyHash, cancel);
    }
}
