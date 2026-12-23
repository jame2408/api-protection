using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.FunctionalTests.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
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

/// <summary>ADR-017 Implementation Rule 6(c): validate-key P99 &lt; 50ms at >= 100 RPS.</summary>
public class ValidateKeySmokeTests(ITestOutputHelper output)
{
    private const int SeededKeys = 1000;
    private const int WarmupRequests = 500;
    private const int MeasuredRequests = 3000;
    private const int Concurrency = 10;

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
                builder => builder.UseSetting("BackgroundJobs:Enabled", "true"));
            host.UseKestrel(0);
            host.StartServer();

            var rawKeys = await SeedKeysAsync(host.Services);
            using var client = host.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateSystemToken());

            var paths = new (string Name, Func<int, (string Key, string Scope)> Request, string? ErrorCode)[]
            {
                ("success", i => (rawKeys[i % rawKeys.Count], "seed:read"), null),
                ("failure: unknown key", _ => (UnknownKey(host.Services), "seed:read"), "KEY_NOT_FOUND"),
                ("failure: scope insufficient", i => (rawKeys[i % rawKeys.Count], "seed:write"), "SCOPE_INSUFFICIENT"),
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
        HttpClient client, string path, Func<int, (string Key, string Scope)> request, string? errorCode, int count)
    {
        // 請求本體先備好，產生金鑰的成本不算進量測。
        var requests = Enumerable.Range(0, count)
            .Select(i => request(i))
            .Select(r => new ValidateKeyEndpoint.Request(r.Key, "203.0.113.10", r.Scope, null))
            .ToList();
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
