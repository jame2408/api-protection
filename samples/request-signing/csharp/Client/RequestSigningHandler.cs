using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace RequestSigning.Client;

/// <summary>
/// 送出前簽章。每次送出都產生新的 created 與 nonce，所以重試用的 handler 要放在它外層；
/// inner handler 必須關閉自動重新導向，否則同一個簽章會被送到另一個網址。
/// </summary>
public sealed class RequestSigningHandler : DelegatingHandler
{
    private const string P256Oid = "1.2.840.10045.3.1.7";

    private readonly string _keyId;
    private readonly ECDsa _privateKey;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string> _nonceFactory;

    public RequestSigningHandler(
        string keyId,
        ECDsa privateKey,
        TimeProvider? timeProvider = null,
        Func<string>? nonceFactory = null)
    {
        if (privateKey.ExportParameters(false).Curve.Oid.Value != P256Oid)
        {
            throw new ArgumentException("Only P-256 keys are supported.", nameof(privateKey));
        }

        _keyId = keyId;
        _privateKey = privateKey;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _nonceFactory = nonceFactory ?? (() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)));
    }

    /// <summary>加上簽章標頭並回傳 signature base（除錯比對用，不含任何祕密）。</summary>
    public async Task<string> SignAsync(HttpRequestMessage request, CancellationToken cancel = default)
    {
        var uri = request.RequestUri is { IsAbsoluteUri: true } absolute
            ? absolute
            : throw new InvalidOperationException("Signing requires an absolute request URI.");

        var components = SignatureProfile.DerivedComponents(request.Method, uri, request.Headers.Host).ToList();

        // ReadAsByteArrayAsync 會先緩衝，之後送出的就是同一份位元組。
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancel);

        request.Headers.Remove("Signature-Input");
        request.Headers.Remove("Signature");
        request.Content?.Headers.Remove("Content-Digest");

        if (body.Length > 0)
        {
            var content = request.Content!;
            content.Headers.ContentType ??= new MediaTypeHeaderValue("application/octet-stream");
            var digest = SignatureProfile.ContentDigest(body);
            content.Headers.TryAddWithoutValidation("Content-Digest", digest);

            // NonValidated 給的是實際送出的字串，不經重新格式化。
            components.Add(("content-type", content.Headers.NonValidated["Content-Type"].ToString().Trim()));
            components.Add(("content-digest", digest));
        }

        var signatureParams = SignatureProfile.SerializeParams(
            components.Select(c => c.Name),
            _timeProvider.GetUtcNow().ToUnixTimeSeconds(),
            _nonceFactory(),
            _keyId);
        var signatureBase = SignatureProfile.BuildSignatureBase(components, signatureParams);
        var signature = Convert.ToBase64String(SignatureProfile.Sign(_privateKey, signatureBase));

        request.Headers.TryAddWithoutValidation("Signature-Input", $"{SignatureProfile.Label}={signatureParams}");
        request.Headers.TryAddWithoutValidation("Signature", $"{SignatureProfile.Label}=:{signature}:");
        return signatureBase;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await SignAsync(request, cancellationToken);
        return await base.SendAsync(request, cancellationToken);
    }

    // 同步路徑不簽章會靜默送出未簽的請求。
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Use SendAsync; synchronous sends are not signed.");
}
