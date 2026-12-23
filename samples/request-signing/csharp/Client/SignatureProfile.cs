using System.Security.Cryptography;
using System.Text;

namespace RequestSigning.Client;

/// <summary>RFC 9421 的 signature base 與本系統的 profile（ADR-037 §3）。只用 BCL。</summary>
public static class SignatureProfile
{
    public const string Tag = "apikeymgmt-v1";
    public const string Label = "sig1";

    /// <summary>RFC 9421 §2.3：covered components 的 Inner List 加參數，順序一經決定即為簽章內容。</summary>
    public static string SerializeParams(
        IEnumerable<string> components, long created, string nonce, string keyId)
    {
        var list = string.Join(' ', components.Select(SfString));
        return $"({list});created={created};nonce={SfString(nonce)};keyid={SfString(keyId)};tag={SfString(Tag)}";
    }

    /// <summary>RFC 9421 §2.5：每行 <c>"name": value</c>，末行是 @signature-params，結尾無換行。</summary>
    public static string BuildSignatureBase(
        IEnumerable<(string Name, string Value)> components, string signatureParams)
    {
        var builder = new StringBuilder();
        foreach (var (name, value) in components)
        {
            // 換行或非 ASCII 會讓使用方能偽造其他行，RFC 要求直接失敗。
            if (value.Any(c => c is < ' ' and not '\t' or > '~'))
            {
                throw new ArgumentException($"Component {name} contains characters that cannot be signed.");
            }

            builder.Append(SfString(name)).Append(": ").Append(value).Append('\n');
        }

        return builder.Append("\"@signature-params\": ").Append(signatureParams).ToString();
    }

    /// <summary>
    /// RFC 9421 §2.2.1–§2.2.7。path 與 query 取 <see cref="Uri"/> 實際會送出的 percent-encoded 形式，不解碼。
    /// </summary>
    public static IReadOnlyList<(string Name, string Value)> DerivedComponents(
        HttpMethod method, Uri uri, string? hostHeader = null)
    {
        return
        [
            // 已知方法送出時會轉大寫；Parse 得到與線路上相同的字串。
            ("@method", HttpMethod.Parse(method.Method).Method),
            ("@authority", Authority(uri, hostHeader)),
            ("@path", uri.AbsolutePath),
            ("@query", uri.Query.Length == 0 ? "?" : uri.Query),
        ];
    }

    /// <summary>RFC 9530 §2。</summary>
    public static string ContentDigest(ReadOnlySpan<byte> content) =>
        $"sha-256=:{Convert.ToBase64String(SHA256.HashData(content))}:";

    /// <summary>RFC 9421 §3.3.4：簽章是固定 64 bytes 的 r‖s，不是 DER。</summary>
    public static byte[] Sign(ECDsa key, string signatureBase) => key.SignData(
        Encoding.ASCII.GetBytes(signatureBase),
        HashAlgorithmName.SHA256,
        DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public static bool Verify(ECDsa key, string signatureBase, ReadOnlySpan<byte> signature) => key.VerifyData(
        Encoding.ASCII.GetBytes(signatureBase),
        signature,
        HashAlgorithmName.SHA256,
        DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    private static string Authority(Uri uri, string? hostHeader)
    {
        var authority = hostHeader;
        if (authority is null)
        {
            var host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.IdnHost;
            authority = uri.IsDefaultPort ? host : $"{host}:{uri.Port}";
        }

        authority = authority.ToLowerInvariant();
        var defaultPort = uri.Scheme == Uri.UriSchemeHttps ? ":443" : ":80";
        return authority.EndsWith(defaultPort, StringComparison.Ordinal)
            ? authority[..^defaultPort.Length]
            : authority;
    }

    /// <summary>RFC 8941 §4.1.6。</summary>
    private static string SfString(string value)
    {
        if (value.Any(c => c is < ' ' or > '~'))
        {
            throw new ArgumentException("Structured field strings are limited to printable ASCII.");
        }

        return $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
    }
}
