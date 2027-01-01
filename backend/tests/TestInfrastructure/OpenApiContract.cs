using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace ApiKeyManagement.TestInfrastructure;

/// <summary>
/// ADR-060 §4：測試主機的每個回應都要在 API 文件宣告過，否則送出請求的那個測試失敗。
/// 只存在於測試。
/// </summary>
public static partial class OpenApiContract
{
    public static bool IsApi(RouteEndpoint endpoint)
        => endpoint.RoutePattern.RawText?.TrimStart('/') is { } route
           && (route.StartsWith("api/", StringComparison.Ordinal)
               || route.StartsWith("internal/", StringComparison.Ordinal));

    /// <summary>"GET /api/v1/scopes"，路徑寫法同 API 文件。</summary>
    public static string Operation(RouteEndpoint endpoint)
        => $"{endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods[0]} {PathOf(endpoint)}";

    public static bool IsDeclared(Endpoint endpoint)
        => endpoint.Metadata.Any(m => m.GetType().Name == "FailureCodesMetadata");

    private static string PathOf(RouteEndpoint endpoint)
        => "/" + RouteConstraint().Replace(endpoint.RoutePattern.RawText!.TrimStart('/'), "{$1}");

    [GeneratedRegex(@"\{(\w+):[^}]*\}")]
    private static partial Regex RouteConstraint();

    internal sealed class StartupFilter : IStartupFilter
    {
        // 宣告與主機設定無關，整個行程產生一次。
        private static readonly ConcurrentDictionary<string, Lazy<Task<JsonObject>>> Documents = new();

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(VerifyAsync);
            next(app);
        };

        private static async Task VerifyAsync(HttpContext context, RequestDelegate next)
        {
            var requestBody = context.Request.Body;
            var received = new CopyingStream(requestBody, context);
            context.Request.Body = received;
            var original = context.Features.Get<IHttpResponseBodyFeature>()!;
            var sent = new CopyingStream(original.Stream, context);
            var feature = new StreamResponseBodyFeature(sent, original);
            context.Features.Set<IHttpResponseBodyFeature>(feature);
            try
            {
                await next(context);
                await feature.Writer.FlushAsync();
            }
            finally
            {
                context.Features.Set(original);
                context.Request.Body = requestBody;
            }

            if (Checked(context) is not { } endpoint
                || context.Response.StatusCode == StatusCodes.Status499ClientClosedRequest
                || context.RequestAborted.IsCancellationRequested)
            {
                return;
            }

            var documents = await Task.WhenAll(
                DocumentAsync(context, "integration"), DocumentAsync(context, "admin"));
            if (Violation(context, endpoint, documents, received.Copied, sent.Copied) is { } violation)
            {
                throw new InvalidOperationException(
                    $"Undocumented exchange (ADR-060): {Operation(endpoint)} answered "
                    + $"{context.Response.StatusCode}: {violation}");
            }
        }

        private static Task<JsonObject> DocumentAsync(HttpContext context, string name)
        {
            var root = context.RequestServices;

            return Documents.GetOrAdd(name, _ => new Lazy<Task<JsonObject>>(async () =>
            {
                var document = await root.GetRequiredKeyedService<IOpenApiDocumentProvider>(name)
                    .GetOpenApiDocumentAsync();

                return JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1))!
                    .AsObject();
            })).Value;
        }

        /// <returns>Null when the exchange is as documented.</returns>
        private static string? Violation(
            HttpContext context, RouteEndpoint endpoint, JsonObject[] documents, byte[] request, byte[] body)
        {
            var method = context.Request.Method.ToLowerInvariant();
            var (document, declared) = documents
                .Select(d => (Document: d, Operation: d["paths"]?[PathOf(endpoint)]?[method]))
                .FirstOrDefault(o => o.Operation is not null);
            var status = context.Response.StatusCode;
            if (declared?["responses"]?[status.ToString(CultureInfo.InvariantCulture)] is not { } listed)
                return $"{Read(body).ErrorCode} the status is not declared.";

            var check = new JsonSchemaCheck(document);
            var response = check.Resolve(listed);

            return ResponseViolation(context, check, response, status, body)
                   ?? (status < 300 ? RequestViolation(check, declared["requestBody"], request) : null);
        }

        private static string? ResponseViolation(
            HttpContext context, JsonSchemaCheck check, JsonNode response, int status, byte[] body)
        {
            var content = response["content"] as JsonObject;
            var mediaType = MediaTypeOf(context.Response.ContentType);
            if (content is null)
                return mediaType is null ? null : $"no body is declared, but it sent {mediaType}.";
            if (mediaType is null || content[mediaType] is not { } media)
                return $"content type {mediaType ?? "(none)"} is not declared.";
            // 檔案下載只核對狀態與 content type。
            if (!IsJson(mediaType))
                return null;

            var (errorCode, isVerdict) = Read(body);
            if (status >= 400 || isVerdict)
            {
                var codes = new HashSet<string>(StringComparer.Ordinal);
                CollectErrorCodes(response, codes);
                if (errorCode is null || !codes.Contains(errorCode))
                    return $"error code {errorCode} is not declared (declared: {string.Join(", ", codes)}).";
            }

            var differences = check.Differences(JsonNode.Parse(body), media["schema"]!);

            return differences.Count == 0
                ? null
                : $"the response body differs: {string.Join("; ", differences)}";
        }

        private static string? RequestViolation(JsonSchemaCheck check, JsonNode? declared, byte[] body)
        {
            if (declared is null)
                return null;
            if (body.Length == 0)
            {
                return declared["required"]?.GetValue<bool>() == true
                    ? "the request body is required by the document, but none was sent."
                    : null;
            }

            var differences = check.Differences(
                JsonNode.Parse(body), declared["content"]!["application/json"]!["schema"]!);

            return differences.Count == 0
                ? null
                : $"the accepted request body differs: {string.Join("; ", differences)}";
        }

        private static (string? ErrorCode, bool IsVerdict) Read(byte[] body)
        {
            if (body.Length == 0)
                return (null, false);

            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
                return (null, false);

            var code = json.RootElement.TryGetProperty("errorCode", out var value) ? value.GetString() : null;
            var isVerdict = json.RootElement.TryGetProperty("valid", out var valid)
                            && valid.ValueKind == JsonValueKind.False;

            return (code, isVerdict);
        }

        private static void CollectErrorCodes(JsonNode? node, HashSet<string> codes)
        {
            switch (node)
            {
                case JsonObject obj:
                    // 範例本文也有 errorCode 欄位，值是字串；這裡只看結構宣告。
                    if (obj["errorCode"] is JsonObject declared && declared["enum"] is JsonArray values)
                        codes.UnionWith(values.Select(v => v!.GetValue<string>()));
                    foreach (var (_, child) in obj)
                        CollectErrorCodes(child, codes);
                    break;
                case JsonArray array:
                    foreach (var child in array)
                        CollectErrorCodes(child, codes);
                    break;
            }
        }
    }

    /// <summary>The API endpoint the request reached, whose exchanges are checked.</summary>
    private static RouteEndpoint? Checked(HttpContext context)
        => context.GetEndpoint() is RouteEndpoint endpoint && IsApi(endpoint)
            ? endpoint
            : null;

    private static string? MediaTypeOf(string? contentType)
        => MediaTypeHeaderValue.TryParse(contentType, out var parsed) ? parsed.MediaType : null;

    private static bool IsJson(string mediaType)
        => mediaType.EndsWith("/json", StringComparison.Ordinal)
           || mediaType.EndsWith("+json", StringComparison.Ordinal);

    /// <summary>Passes everything through, keeping a copy of the JSON bodies the check reads.</summary>
    private sealed class CopyingStream(Stream inner, HttpContext context) : Stream
    {
        private readonly MemoryStream _copy = new();

        public byte[] Copied => _copy.ToArray();

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        private void Keep(ReadOnlySpan<byte> bytes, string? contentType)
        {
            if (Checked(context) is not null && MediaTypeOf(contentType) is { } mediaType && IsJson(mediaType))
                _copy.Write(bytes);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Keep(buffer.AsSpan(offset, count), context.Response.ContentType);
            inner.Write(buffer, offset, count);
        }

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Keep(buffer.Span, context.Response.ContentType);
            await inner.WriteAsync(buffer, cancellationToken);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken);
            Keep(buffer.Span[..read], context.Request.ContentType);

            return read;
        }

        public override Task<int> ReadAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            Keep(buffer.AsSpan(offset, read), context.Request.ContentType);

            return read;
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
