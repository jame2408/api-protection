using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RequestSigning.Client;

namespace PerfTool;

/// <summary>
/// 依需求簽一批 validate-key 請求本體（一行一個 JSON）。簽章在取用當下產生，<c>created</c> 不會過期，
/// 每個 nonce 只發出一次。
/// </summary>
internal static class Signer
{
    private const string Authority = "api.example.com";
    private static readonly byte[] Content = Encoding.ASCII.GetBytes("""{"sku":"perf","quantity":1,"note":"load test"}""");
    private static readonly string BodyHash = Convert.ToBase64String(SHA256.HashData(Content));
    private static readonly string EmptyHash = Convert.ToBase64String(SHA256.HashData([]));

    public static async Task RunAsync(string dataDir)
    {
        var keys = (await File.ReadAllLinesAsync(Path.Combine(dataDir, "signers.txt")))
            .Select(line => line.Split(' '))
            .ToArray();
        // 載入一把 P-384 私鑰約 1ms：先全部載入，量測時才不會卡在簽章器。
        var cache = new ECDsa[keys.Length];
        Parallel.For(0, keys.Length, i => cache[i] = Import(keys[i]));
        var hot = Math.Min(100, keys.Length);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseUrls("http://0.0.0.0:8090");
        var app = builder.Build();

        app.MapGet("/health", () => "ok");
        app.MapGet("/batch", (int n) =>
        {
            var output = new StringBuilder();
            for (var i = 0; i < Math.Clamp(n, 1, 500); i++)
            {
                // 20% 流量集中在少數熱門金鑰。
                var index = Random.Shared.Next(100) < 20 ? Random.Shared.Next(hot) : Random.Shared.Next(keys.Length);
                var key = cache[index];
                // ECDsa 實例不保證可並行使用。
                lock (key)
                    output.Append(Sign(keys[index][0], key, Random.Shared.Next(2) == 0)).Append('\n');
            }

            return Results.Text(output.ToString());
        });

        await app.RunAsync();
    }

    private static ECDsa Import(string[] line)
    {
        var raw = Convert.FromBase64String(line[1]);
        return ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP384,
            D = raw[..48],
            Q = new ECPoint { X = raw[48..96], Y = raw[96..] },
        });
    }

    private static string Sign(string keyId, ECDsa key, bool withContent)
    {
        var method = withContent ? HttpMethod.Post : HttpMethod.Get;
        var uri = new Uri($"https://{Authority}/orders");
        var components = SignatureProfile.DerivedComponents(method, uri).ToList();
        string? contentType = null, digest = null;
        if (withContent)
        {
            contentType = "application/json";
            digest = SignatureProfile.ContentDigest(Content);
            components.Add(("content-type", contentType));
            components.Add(("content-digest", digest));
        }

        var parameters = SignatureProfile.SerializeParams(
            components.Select(c => c.Name), DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)), keyId);
        var signature = SignatureProfile.Sign(key, SignatureProfile.BuildSignatureBase(components, parameters));

        return JsonSerializer.Serialize(new
        {
            sourceIp = "203.0.113.10",
            requestedScope = "orders:read",
            environment = "Production",
            signature = new
            {
                method = method.Method,
                authority = Authority,
                path = "/orders",
                contentType,
                contentDigest = digest,
                bodySha256 = withContent ? BodyHash : EmptyHash,
                signatureInput = $"{SignatureProfile.Label}={parameters}",
                signature = $"{SignatureProfile.Label}=:{Convert.ToBase64String(signature)}:",
            },
        });
    }
}
