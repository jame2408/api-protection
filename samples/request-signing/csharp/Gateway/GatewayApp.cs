using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;

namespace RequestSigning.Gateway;

/// <summary>
/// 參考 Gateway。ADR-037 §4 的四項義務：authority 用對外主機名稱、path／query 用原始值、
/// bodySha256 自己算、驗證通過前不轉發。本身不驗章，只提供事實。
/// 沒有簽章標頭時接受 Bearer 金鑰（SOP-04 步驟 4、5）；兩種結果都不快取。
/// </summary>
public static class GatewayApp
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static WebApplication Create(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var options = builder.Configuration.GetSection("Gateway").Get<GatewayOptions>() ?? new GatewayOptions();
        string[] required =
        [
            options.ValidateKeyUrl,
            string.IsNullOrWhiteSpace(options.ServiceTokenFile) ? options.ServiceToken : options.ServiceTokenFile,
            options.PublicAuthority,
            options.Upstream,
        ];
        if (required.Any(string.IsNullOrWhiteSpace) || options.Routes.Count == 0)
        {
            throw new InvalidOperationException(
                "Gateway:ValidateKeyUrl, ServiceToken (or ServiceTokenFile), PublicAuthority, Upstream and Routes are required.");
        }

        if (options.Environment is not ("Sandbox" or "Production"))
        {
            throw new InvalidOperationException("Gateway:Environment must be Sandbox or Production.");
        }

        var app = builder.Build();
        var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(10),
        };
        app.Lifetime.ApplicationStopped.Register(http.Dispose);
        app.Run(context => HandleAsync(context, options, http));
        return app;
    }

    private static async Task HandleAsync(HttpContext context, GatewayOptions options, HttpClient http)
    {
        var cancel = context.RequestAborted;
        var request = context.Request;

        // RawTarget 是解碼與正規化之前的字串：簽章比對與轉發都用它，兩邊看到的才是同一個請求。
        var target = context.Features.Get<IHttpRequestFeature>()!.RawTarget;
        var queryStart = target.IndexOf('?');
        var path = queryStart < 0 ? target : target[..queryStart];
        var query = queryStart < 0 ? "?" : target[queryStart..];
        if (!IsUnambiguousPath(path))
        {
            await RejectAsync(context, 400, "PATH_NOT_ALLOWED");
            return;
        }

        var route = Matches(options, request.Method, path, StringComparison.Ordinal)
            .MaxBy(PrefixLength);
        if (route is null)
        {
            await RejectAsync(context, 404, "ROUTE_NOT_FOUND");
            return;
        }

        // 上游不分大小寫時，/orders/EXPORT 實際打到 /orders/export；不能用較寬的 /orders 規則放行。
        if (options.CaseInsensitiveUpstream
            && Matches(options, request.Method, path, StringComparison.OrdinalIgnoreCase).Any(r =>
                PrefixLength(r) > PrefixLength(route)
                || (PrefixLength(r) == PrefixLength(route) && r.Scope != route.Scope)))
        {
            await RejectAsync(context, 400, "PATH_NOT_ALLOWED");
            return;
        }

        var signatureInput = FieldValue(request, "Signature-Input");
        var signature = FieldValue(request, "Signature");
        // 帶了任一個簽章標頭就照簽章處理，缺另一個時不退回 Bearer。
        var apiKey = signatureInput is null && signature is null ? BearerToken(request) : null;
        if (apiKey is null && (signatureInput is null || signature is null))
        {
            Challenge(context, options, "Signature");
            await RejectAsync(context, 401, "SIGNATURE_MISSING");
            return;
        }

        // Content-Encoding 不在必簽元件內，轉發它等於讓未簽的標頭改變內容的解讀。
        if (request.Headers.ContainsKey("Content-Encoding"))
        {
            await RejectAsync(context, 415, "CONTENT_ENCODING_NOT_SUPPORTED");
            return;
        }

        var body = await ReadBodyAsync(request, options.MaxBodyBytes, cancel);
        if (body is null)
        {
            await RejectAsync(context, 413, "PAYLOAD_TOO_LARGE");
            return;
        }

        var contentType = FieldValue(request, "Content-Type");
        var contentDigest = FieldValue(request, "Content-Digest");
        var facts = apiKey is null
            ? new SignatureFacts(
                request.Method,
                options.PublicAuthority.ToLowerInvariant(),
                path,
                query,
                contentType,
                contentDigest,
                Convert.ToBase64String(body.Value.Sha256),
                signatureInput!,
                signature!)
            : null;
        var validation = new ValidateKeyRequest(
            facts,
            apiKey,
            SourceIp(context),
            route.Scope,
            options.Environment);

        var result = await ValidateAsync(http, options, validation, cancel);
        if (result is null)
        {
            // 驗不了就不放行。
            await RejectAsync(context, 503, "VALIDATION_UNAVAILABLE");
            return;
        }

        if (!result.Valid)
        {
            var status = result.HttpStatusHint ?? 401;
            if (status == 401)
            {
                Challenge(context, options, apiKey is null ? "Signature" : "Bearer");
            }

            await RejectAsync(
                context, status, result.ErrorCode ?? (apiKey is null ? "SIGNATURE_INVALID" : "KEY_INVALID"));
            return;
        }

        // Content-Digest 只有在簽章涵蓋時才轉發。
        string[] contentHeaders = apiKey is null ? ["Content-Type", "Content-Digest"] : ["Content-Type"];
        await ForwardAsync(context, options, http, target, body.Value.Bytes, contentHeaders, result);
    }

    private static async Task<ValidateKeyResponse?> ValidateAsync(
        HttpClient http, GatewayOptions options, ValidateKeyRequest validation, CancellationToken cancel)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, options.ValidateKeyUrl)
        {
            Content = JsonContent.Create(validation, options: Json),
        };
        try
        {
            // 權杖有時效；指定檔案時每次重讀，換權杖不必重啟。讀不到就是驗不了。
            var token = string.IsNullOrWhiteSpace(options.ServiceTokenFile)
                ? options.ServiceToken
                : (await File.ReadAllTextAsync(options.ServiceTokenFile, cancel)).Trim();
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await http.SendAsync(message, cancel);
            return response.StatusCode == HttpStatusCode.OK
                ? await response.Content.ReadFromJsonAsync<ValidateKeyResponse>(Json, cancel)
                : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException
            or UnauthorizedAccessException or FormatException
            || (e is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            return null;
        }
    }

    private static async Task ForwardAsync(
        HttpContext context,
        GatewayOptions options,
        HttpClient http,
        string target,
        byte[] body,
        string[] contentHeaders,
        ValidateKeyResponse identity)
    {
        var cancel = context.RequestAborted;
        var uri = new Uri(
            options.Upstream.TrimEnd('/') + target,
            new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
        using var message = new HttpRequestMessage(new HttpMethod(context.Request.Method), uri);
        if (body.Length > 0)
        {
            message.Content = new ByteArrayContent(body);
            foreach (var name in contentHeaders)
            {
                message.Content.Headers.TryAddWithoutValidation(name, FieldValue(context.Request, name));
            }
        }

        // 只帶白名單內的標頭：沒有簽到的內容上游不該看到，身分標頭只能由這裡填。
        message.Headers.TryAddWithoutValidation("Accept", context.Request.Headers.Accept.ToString());
        message.Headers.TryAddWithoutValidation("X-Tenant-Id", identity.TenantId);
        message.Headers.TryAddWithoutValidation("X-Consumer-Id", identity.ConsumerId);
        message.Headers.TryAddWithoutValidation("X-Api-Key-Id", identity.KeyId);

        try
        {
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancel);
            context.Response.StatusCode = (int)response.StatusCode;
            context.Response.ContentType = response.Content.Headers.ContentType?.ToString();
            await response.Content.CopyToAsync(context.Response.Body, cancel);
        }
        catch (Exception e) when (!context.Response.HasStarted
            && (e is HttpRequestException || (e is TaskCanceledException && !cancel.IsCancellationRequested)))
        {
            await RejectAsync(context, 502, "UPSTREAM_UNAVAILABLE");
        }
    }

    /// <summary>
    /// 上游可能先解碼、正規化或截掉參數才路由；凡是讓授權判斷的路徑與實際處理的路徑可能不同的寫法一律拒絕。
    /// </summary>
    private static bool IsUnambiguousPath(string path)
    {
        if (!path.StartsWith('/') || path.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        for (var i = 0; i < path.Length; i++)
        {
            var c = path[i];
            if (c == '%')
            {
                if (i + 2 >= path.Length
                    || !char.IsAsciiHexDigitUpper(path[i + 1])
                    || !char.IsAsciiHexDigitUpper(path[i + 2]))
                {
                    return false;
                }

                var decoded = (char)Convert.ToByte(path.Substring(i + 1, 2), 16);
                // unreserved 字元不需要編碼；其餘這些解碼後會改變路徑結構或被再解碼一次。
                if (char.IsAsciiLetterOrDigit(decoded) || "-._~/\\;%".Contains(decoded) || decoded is < ' ' or '\u007f')
                {
                    return false;
                }

                i += 2;
            }
            else if (c is <= ' ' or >= '\u007f' or ';' or '\\' or '#')
            {
                return false;
            }
        }

        // 編碼過的點已在上面拒絕，原文比對即可。
        return path.Split('/').All(segment => segment is not "." and not "..");
    }

    private static IEnumerable<GatewayRoute> Matches(
        GatewayOptions options, string method, string path, StringComparison comparison) =>
        options.Routes.Where(r =>
            r.Method == method
            && (path.Equals(r.PathPrefix, comparison) || path.StartsWith(r.PathPrefix.TrimEnd('/') + "/", comparison)));

    private static int PrefixLength(GatewayRoute route) => route.PathPrefix.TrimEnd('/').Length;

    /// <summary>RFC 9421 §2.1：同名欄位多行時去頭尾空白後以「, 」串接；沒有則為 null。</summary>
    private static string? FieldValue(HttpRequest request, string name) =>
        request.Headers.TryGetValue(name, out var values)
            ? string.Join(", ", values.Select(v => v?.Trim()))
            : null;

    private static async Task<(byte[] Bytes, byte[] Sha256)?> ReadBodyAsync(
        HttpRequest request, int maxBytes, CancellationToken cancel)
    {
        if (request.ContentLength > maxBytes)
        {
            return null;
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancel)) > 0)
        {
            // chunked 沒有 Content-Length，邊讀邊檢查。
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            hash.AppendData(chunk, 0, read);
            buffer.Write(chunk, 0, read);
        }

        return (buffer.ToArray(), hash.GetHashAndReset());
    }

    // 前面還有 LB 時要改用 ForwardedHeaders 並只信任已知代理。
    private static string SourceIp(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress!;
        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }

    private static string? BearerToken(HttpRequest request)
    {
        const string scheme = "Bearer ";
        var value = FieldValue(request, "Authorization");
        return value is not null
            && value.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)
            && value[scheme.Length..].Trim() is { Length: > 0 } token
                ? token
                : null;
    }

    // RFC 9110 §15.5.2：401 必須帶 WWW-Authenticate。訊息簽章沒有註冊的 scheme，用描述性的名稱。
    private static void Challenge(HttpContext context, GatewayOptions options, string scheme) =>
        context.Response.Headers.WWWAuthenticate = $"{scheme} realm=\"{options.PublicAuthority}\"";

    private static Task RejectAsync(HttpContext context, int status, string errorCode)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { errorCode }, context.RequestAborted);
    }

    private sealed record ValidateKeyRequest(
        SignatureFacts? Signature, string? ApiKey, string SourceIp, string RequestedScope, string Environment);

    private sealed record SignatureFacts(
        string Method,
        string Authority,
        string Path,
        string Query,
        string? ContentType,
        string? ContentDigest,
        string BodySha256,
        string SignatureInput,
        string Signature);

    private sealed record ValidateKeyResponse(
        bool Valid, string? KeyId, string? TenantId, string? ConsumerId, string? ErrorCode, int? HttpStatusHint);
}
