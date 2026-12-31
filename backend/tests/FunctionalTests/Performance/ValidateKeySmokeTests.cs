using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.FunctionalTests.Messaging;
using ApiKeyManagement.FunctionalTests.Signatures;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace ApiKeyManagement.FunctionalTests.Performance;

/// <summary>Runs only when PERF_SMOKE=1: the numbers depend on the machine, so CI must not gate on them.</summary>
public sealed class PerfSmokeFactAttribute : FactAttribute
{
    public PerfSmokeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("PERF_SMOKE") != "1")
            Skip = "perf smoke: set PERF_SMOKE=1 to run";
    }
}

/// <summary>
/// ADR-017 Implementation Rule 6(c): validate-key P99 &lt; 50ms at >= 100 RPS. The signature path (ADR-037)
/// meets the same bar while the nonce cleanup deletes underneath it.
/// </summary>
public class ValidateKeySmokeTests(ITestOutputHelper output)
{
    private const int SeededKeys = 1000;
    private const int WarmupRequests = 500;
    private const int MeasuredRequests = 3000;
    private const int Concurrency = 10;
    private const int SignatureKeys = 100;
    private const int ExpiredNonces = 100_000;

    private sealed record Measurement(string Path, double P50, double P95, double P99, double Rps, int Unexpected);

    [PerfSmokeFact]
    [Trait("Category", "Performance")]
    public async Task ValidateKey_MeetsLatencyAndThroughputTargets()
    {
        // 自建容器而非 class fixture：略過時不得啟動任何東西。
        var fixture = new MessagingFixture();
        await fixture.InitializeAsync();
        try
        {
            // 走 loopback 上的 Kestrel，背景工作（遙測落盤、relay）照常跑，比 TestServer 接近實況。
            await using var host = fixture.Factory.WithWebHostBuilder(
                builder => builder
                    .UseSetting("BackgroundJobs:Enabled", "true")
                    .UseSetting("BackgroundJobs:SignatureNonceCleanupInterval", "00:00:00.100"));
            host.UseKestrel(0);
            host.StartServer();

            var rawKeys = await SeedKeysAsync(host.Services);
            using var signer = new TestSigner();
            var signatureKeys = await SeedSignatureKeysAsync(host.Services, signer);
            var now = host.Services.GetRequiredService<TimeProvider>().GetUtcNow().ToUnixTimeSeconds();
            using var client = host.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateKeyValidatorToken());

            ValidateKeyEndpoint.Request Bearer(string key, string scope) => new(key, "203.0.113.10", scope, "Production", null);
            var paths = new (string Name, Func<int, ValidateKeyEndpoint.Request> Request, string? ErrorCode)[]
            {
                ("success", i => Bearer(rawKeys[i % rawKeys.Count], "seed:read"), null),
                ("failure: unknown key", _ => Bearer(UnknownKey(host.Services), "seed:read"), "KEY_NOT_FOUND"),
                ("failure: scope insufficient", i => Bearer(rawKeys[i % rawKeys.Count], "seed:write"), "SCOPE_INSUFFICIENT"),
                ("signature: success", i => Signed(signer, signatureKeys[i % signatureKeys.Count], now), null),
            };

            output.WriteLine(
                $"environment: {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}, " +
                $"{Environment.ProcessorCount} CPUs, {RuntimeInformation.FrameworkDescription}, " +
                $"{typeof(ValidateKeySmokeTests).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyConfigurationAttribute), false).Cast<System.Reflection.AssemblyConfigurationAttribute>().Single().Configuration}; " +
                "Kestrel on loopback, PostgreSQL 17 / Redis 7 / RabbitMQ 4 containers, load generator in the same process");
            output.WriteLine(
                $"load: {SeededKeys} keys, {Concurrency} concurrent, {WarmupRequests} warmup + {MeasuredRequests} measured requests per path");

            var measurements = new List<Measurement>();
            foreach (var path in paths)
            {
                await RunAsync(client, path.Name, path.Request, path.ErrorCode, WarmupRequests);
                // 量測期間清理工作一直有東西可刪。
                await SeedExpiredNoncesAsync(host.Services);
                var measured = await RunAsync(client, path.Name, path.Request, path.ErrorCode, MeasuredRequests);
                measurements.Add(measured);
                output.WriteLine(
                    $"{measured.Path}: P50 {measured.P50:F2}ms, P95 {measured.P95:F2}ms, " +
                    $"P99 {measured.P99:F2}ms, {measured.Rps:F0} RPS, unexpected responses {measured.Unexpected}");
            }

            measurements.Should().AllSatisfy(m =>
            {
                m.Unexpected.Should().Be(0, m.Path);
                m.P99.Should().BeLessThan(50, m.Path);
                m.Rps.Should().BeGreaterThanOrEqualTo(100, m.Path);
            });
            using var scope = host.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.SignatureNonces.CountAsync(n => n.Nonce.StartsWith("expired-")))
                .Should().Be(0, "the cleanup ran during the measurement");
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    private static async Task<IReadOnlyList<string>> SeedKeysAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var context = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = "perf-tenant" };
        for (var i = 0; i < SeededKeys; i++)
            context.AddSeedKey($"perf-{i}", consumerId: $"perf-consumer-{i % 100}");
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        return [.. context.SeededRawKeys.Values];
    }

    private static async Task<IReadOnlyList<Guid>> SeedSignatureKeysAsync(IServiceProvider services, TestSigner signer)
    {
        using var scope = services.CreateScope();
        var context = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = "perf-tenant" };
        var ids = new List<Guid>();
        for (var i = 0; i < SignatureKeys; i++)
        {
            // thumbprint 唯一：每把金鑰要自己的金鑰對；簽署端共用同一組不影響驗章成本。
            using var own = i == 0 ? null : new TestSigner();
            var key = context.AddSeedSignatureKey($"perf-signed-{i}", own ?? signer, "seed:read", $"perf-signed-{i}");
            db(scope).Entry(key).Property(k => k.PublicKeySpki).CurrentValue = signer.PublicKeySpki;
            ids.Add(key.Id);
        }

        await db(scope).SaveChangesAsync();
        return ids;

        static AppDbContext db(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<AppDbContext>();
    }

    private static async Task SeedExpiredNoncesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "SignatureNonces" ("KeyId", "Nonce", "ExpiresAt")
            SELECT gen_random_uuid(), 'expired-' || i, now() - interval '1 day' FROM generate_series(1, {ExpiredNonces}) i
            """);
    }

    private static ValidateKeyEndpoint.Request Signed(TestSigner signer, Guid keyId, long now)
    {
        var signed = signer.Sign(
            [("@method", "GET"), ("@authority", "api.example.com"), ("@path", "/orders"), ("@query", "?")],
            TestSigner.Parameters(keyId, now, TestSigner.NewNonce()));
        return new(
            null, "203.0.113.10", "seed:read", "Production", null,
            new ValidateKeyEndpoint.SignatureRequest(
                "GET", "api.example.com", "/orders", null, null, null,
                Convert.ToBase64String(SHA256.HashData([])), signed.SignatureInput, signed.Signature));
    }

    // 格式合法但沒落庫：走完雜湊與 DB 查找才失敗。
    private static string UnknownKey(IServiceProvider services)
    {
        var (_, rawKey) = KeyLifecycle.Domain.ApiKey.Create(
            consumerId: "perf-consumer",
            tenantId: "perf-tenant",
            name: "unpersisted",
            environment: "Production",
            scopes: ["seed:read"],
            expiresAt: DateTimeOffset.UtcNow.AddDays(30),
            policyId: Guid.NewGuid(),
            hasher: services.GetRequiredService<KeyLifecycle.Domain.IApiKeyHasher>());
        return rawKey;
    }

    private static async Task<Measurement> RunAsync(
        HttpClient client, string path, Func<int, ValidateKeyEndpoint.Request> request, string? errorCode, int count)
    {
        // 請求本體先備好，產生金鑰與簽章的成本不算進量測。
        var requests = Enumerable.Range(0, count).Select(request).ToList();
        var latencies = new ConcurrentBag<double>();
        var unexpected = 0;

        var total = Stopwatch.StartNew();
        await Parallel.ForEachAsync(
            requests,
            new ParallelOptions { MaxDegreeOfParallelism = Concurrency },
            async (body, cancel) =>
            {
                var started = Stopwatch.GetTimestamp();
                using var response = await client.PostAsJsonAsync(ValidateKeyEndpoint.Route, body, cancel);
                var json = await response.Content.ReadAsStringAsync(cancel);
                latencies.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);

                if (response.StatusCode != HttpStatusCode.OK || !Matches(json, errorCode))
                    Interlocked.Increment(ref unexpected);
            });
        total.Stop();

        var sorted = latencies.Order().ToArray();
        // nearest-rank percentile
        double Percentile(int p) => sorted[(int)Math.Ceiling(sorted.Length * p / 100.0) - 1];

        return new Measurement(
            path, Percentile(50), Percentile(95), Percentile(99), count / total.Elapsed.TotalSeconds, unexpected);
    }

    private static bool Matches(string json, string? errorCode)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return errorCode is null
            ? root.GetProperty("valid").GetBoolean()
            : root.GetProperty("errorCode").GetString() == errorCode;
    }
}
