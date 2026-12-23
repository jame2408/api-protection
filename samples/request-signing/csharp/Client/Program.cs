using System.Net.Http.Headers;
using System.Security.Cryptography;
using RequestSigning.Client;

// sign：只輸出要帶的標頭（可交給 curl -H @file，verify.sh 用它做竄改與重送）。
// send：實際送出，印出狀態碼與回應。
var options = new Dictionary<string, string>();
for (var i = 1; i + 1 < args.Length; i += 2)
{
    options[args[i]] = args[i + 1];
}

if (args is not [("sign" or "send"), ..]
    || !options.ContainsKey("--url") || !options.ContainsKey("--key-id") || !options.ContainsKey("--key"))
{
    Console.Error.WriteLine(
        "usage: sign|send --url <url> --key-id <id> --key <private.pem> [--method GET] "
        + "[--body-file <path>] [--content-type application/json] [--created <unix seconds>]");
    return 2;
}

using var key = ECDsa.Create();
key.ImportFromPem(File.ReadAllText(options["--key"]));

var timeProvider = options.TryGetValue("--created", out var created)
    ? new FixedTimeProvider(DateTimeOffset.FromUnixTimeSeconds(long.Parse(created)))
    : TimeProvider.System;
var signer = new RequestSigningHandler(options["--key-id"], key, timeProvider)
{
    InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false },
};

using var request = new HttpRequestMessage(
    new HttpMethod(options.GetValueOrDefault("--method", "GET")), options["--url"]);
if (options.TryGetValue("--body-file", out var bodyFile))
{
    request.Content = new ByteArrayContent(File.ReadAllBytes(bodyFile));
    request.Content.Headers.ContentType =
        MediaTypeHeaderValue.Parse(options.GetValueOrDefault("--content-type", "application/json"));
}

if (args[0] == "sign")
{
    await signer.SignAsync(request);
    var headers = request.Headers.NonValidated.AsEnumerable();
    if (request.Content is not null)
    {
        headers = headers.Concat(request.Content.Headers.NonValidated);
    }

    foreach (var header in headers)
    {
        Console.WriteLine($"{header.Key}: {header.Value}");
    }

    return 0;
}

using var client = new HttpClient(signer);
using var response = await client.SendAsync(request);
Console.WriteLine($"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
return response.IsSuccessStatusCode ? 0 : 1;

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
