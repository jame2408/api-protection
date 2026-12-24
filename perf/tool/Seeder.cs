using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Signatures;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace PerfTool;

internal static class Seeder
{
    private const int HotKeys = 100;
    private const int ConsumersPerTenant = 20;
    private const string SourceIp = "203.0.113.10";
    private const string Scope = "orders:read";
    private const int UnrelatedScopes = 3000;

    public static async Task RunAsync(string connectionString, string pepper, string dataDir)
    {
        var keys = Env("PERF_KEYS", 100_000);
        var tenants = Env("PERF_TENANTS", 1_000);
        var audits = Env("PERF_AUDIT", 1_000_000);

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
        await using var db = new AppDbContext(options);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        var manifestPath = Path.Combine(dataDir, "manifest.json");
        await using (var check = new NpgsqlCommand("SELECT count(*) FROM \"Tenants\"", connection))
        {
            if ((long)(await check.ExecuteScalarAsync())! > 0)
            {
                if (!File.Exists(manifestPath))
                    throw new InvalidOperationException("Database already has data but no manifest; remove the volume.");
                Console.WriteLine("seed: data already present, skipped");
                return;
            }
        }

        var hasher = new HmacApiKeyHasher(Options.Create(new ApiKeyHashingOptions { Pepper = pepper }));
        var now = DateTimeOffset.UtcNow;
        var actor = new Actor(ActorType.System, "perf-seed", "Perf Seed");

        static string TenantId(int t) => $"perf-tenant-{t:D4}";
        static string ConsumerId(int t, int c) => $"perf-consumer-{t:D4}-{c:D2}";

        await CopyWriter.WriteAsync(db, connection, Enumerable.Range(0, tenants)
            .Select(t => Tenant.Create(TenantId(t), $"Perf Tenant {t:D4}", now.AddDays(-120))));
        await CopyWriter.WriteAsync(db, connection,
            from t in Enumerable.Range(0, tenants)
            from c in Enumerable.Range(0, ConsumersPerTenant)
            select Consumer.Create(ConsumerId(t, c), TenantId(t), $"consumer-{c:D2}", "perf", now.AddDays(-120)));

        var bearer = new List<string>(keys / 2);
        var revoked = new List<string>();
        var expired = new List<string>();
        var signers = new List<string>(keys / 2);
        var samples = new List<object>();
        var apiKeys = new List<ApiKey>(keys);
        var policies = new List<AccessPolicy>(keys);
        var officeRange = CidrRange.Parse("203.0.113.0/24").Value;

        for (var i = 0; i < keys; i++)
        {
            // 每個 consumer 的金鑰數固定，遠低於 10 把 Active 上限。
            var consumer = i / 2 % (tenants * ConsumersPerTenant);
            var (t, c) = (consumer / ConsumersPerTenant, consumer % ConsumersPerTenant);
            var keyId = Guid.NewGuid();
            var policy = AccessPolicy.CreateDefault(keyId, TenantId(t), now);
            if (i % 10 is 4 or 5)
                policy.UpdateIpAllowlist([officeRange], now);

            // 10% 撤銷、5% 到期，兩種憑證各半。
            var state = i / 2 % 20;
            var expiresAt = state == 2 ? now.AddDays(-1) : now.AddDays(300);
            IReadOnlyList<string> scopes = i % 3 == 0 ? [Scope, "orders:write"] : [Scope];
            ApiKey key;
            string? raw = null;
            ECParameters? signing = null;
            if (i % 2 == 0)
            {
                (key, raw) = ApiKey.Create(
                    ConsumerId(t, c), TenantId(t), $"perf-{i}", "Production", scopes, expiresAt, policy.Id, hasher, keyId);
            }
            else
            {
                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                if (!SignaturePublicKey.TryParse(ecdsa.ExportSubjectPublicKeyInfoPem(), out var spki, out var thumbprint))
                    throw new InvalidOperationException("Generated public key was rejected.");
                signing = ecdsa.ExportParameters(true);
                key = ApiKey.CreateSigned(
                    ConsumerId(t, c), TenantId(t), $"perf-{i}", "Production", scopes, expiresAt, policy.Id,
                    spki, thumbprint, keyId);
            }

            if (state is 0 or 1)
                key.Revoke("perf seed", actor);
            else if (state == 2)
                key.Expire(now);
            key.ClearDomainEvents();
            policy.ClearDomainEvents();
            apiKeys.Add(key);
            policies.Add(policy);

            if (raw is not null)
            {
                if (state is 0 or 1) revoked.Add(raw);
                else if (state == 2) expired.Add(raw);
                else bearer.Add(raw);
            }
            else if (state > 2 && signing is { } p)
            {
                signers.Add($"{keyId:D} {Convert.ToBase64String([.. p.D!, .. p.Q.X!, .. p.Q.Y!])}");
            }

            if (state > 2 && samples.Count < 200 && t < 10)
                samples.Add(new { tenantId = key.TenantId, consumerId = key.ConsumerId, keyId });
        }

        // 各團隊登記、尚未使用的 scope：驗證的成本不得隨登記數成長。
        await CopyWriter.WriteAsync(db, connection, Enumerable.Range(0, UnrelatedScopes).Select(
            i => new ScopeRegistryEntry($"team-{i % 200:D3}:resource-{i:D5}") { RequiresSignature = true }));
        await CopyWriter.WriteAsync(db, connection, apiKeys);
        await CopyWriter.WriteAsync(db, connection, policies);
        Console.WriteLine($"seed: {apiKeys.Count} keys");

        // 前 10 個租戶是大租戶（各 3%），匯出與查詢情境用它們。
        var bigShare = Math.Max(audits * 3 / 100, 1);
        await CopyWriter.WriteAsync(db, connection, Enumerable.Range(0, audits).Select(i =>
        {
            var tenant = i < bigShare * 10 ? i / bigShare : 10 + (i % Math.Max(tenants - 10, 1));
            return new AuditEntry
            {
                EventId = Guid.NewGuid(),
                TenantId = TenantId(Math.Min(tenant, tenants - 1)),
                ActorType = "User",
                ActorId = "perf-user",
                ActorName = "Perf User",
                Action = i % 4 == 0 ? "KeyRevoked" : "KeyCreated",
                ResourceType = "ApiKey",
                ResourceId = apiKeys[i % apiKeys.Count].Id.ToString(),
                SnapshotAfter = """{"status":"Active","environment":"Production"}""",
                SourceIp = SourceIp,
                OccurredAt = now.AddSeconds(-(i % (90 * 86400))),
                CorrelationId = Guid.NewGuid(),
            };
        }));
        Console.WriteLine($"seed: {audits} audit entries");

        // 一條只通知、實務上打不到門檻的規則：偵測引擎照常逐金鑰評估，但不會鎖住受測金鑰。
        var condition = RuleCondition.Create(new RuleConditionInput(
            "REQUEST_RATE", "PT1M", "GT", new ThresholdInput("static", 1_000_000, null, null))).Value;
        var rule = DetectionRule.Create("perf-request-rate", condition, RuleAction.Notify, TimeSpan.FromMinutes(10), now);
        await CopyWriter.WriteAsync(db, connection, [rule]);
        var alerts = Enumerable.Range(0, 20).Select(i => SecurityAlert.Raise(
            TenantId(0), rule.Id, apiKeys[i].Id, Severity.Medium,
            new AlertDetails("REQUEST_RATE", 1, 2, TimeSpan.FromMinutes(1)), now)).ToList();
        await CopyWriter.WriteAsync(db, connection, alerts);

        await using (var analyze = new NpgsqlCommand("ANALYZE", connection) { CommandTimeout = 300 })
            await analyze.ExecuteNonQueryAsync();

        // 熱門金鑰放在最前面；順序打散，避免熱門金鑰集中在同一租戶。
        Random.Shared.Shuffle(CollectionsMarshal.AsSpan(bearer));
        Random.Shared.Shuffle(CollectionsMarshal.AsSpan(signers));
        Directory.CreateDirectory(dataDir);
        await File.WriteAllLinesAsync(Path.Combine(dataDir, "bearer.txt"), bearer);
        await File.WriteAllLinesAsync(Path.Combine(dataDir, "signers.txt"), signers);

        // 無效金鑰：每行「預期錯誤碼 <tab> 金鑰」。
        var invalid = new List<string>();
        for (var i = 0; i < 2000; i++)
        {
            var (_, unknown) = ApiKey.Create(
                "none", TenantId(0), "unpersisted", "Production", [Scope], now.AddDays(1), Guid.NewGuid(), hasher);
            invalid.Add($"KEY_NOT_FOUND\t{unknown}");
        }

        invalid.AddRange(Enumerable.Range(0, 300).Select(i => $"KEY_FORMAT_INVALID\tapk_perf_prod_{i:D32}_zzzz"));
        invalid.AddRange(revoked.Take(1000).Select(k => $"KEY_REVOKED\t{k}"));
        invalid.AddRange(expired.Take(700).Select(k => $"KEY_EXPIRED\t{k}"));
        await File.WriteAllLinesAsync(Path.Combine(dataDir, "invalid.txt"), invalid);

        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(new
        {
            keys,
            tenants,
            audits,
            hotKeys = HotKeys,
            samples,
            alerts = alerts.Select(a => a.Id),
            ruleId = rule.Id,
        }));
        Console.WriteLine($"seed: done ({bearer.Count} valid bearer, {signers.Count} valid signature keys)");
    }

    private static int Env(string name, int fallback)
        => int.TryParse(Environment.GetEnvironmentVariable(name), out var value) ? value : fallback;
}
