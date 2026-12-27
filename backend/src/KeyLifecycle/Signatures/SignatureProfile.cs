using System.Security.Cryptography;
using System.Text;

namespace ApiKeyManagement.KeyLifecycle.Signatures;

/// <summary>What the gateway observed (ADR-037 §4). <paramref name="BodySha256"/> is its own hash of the content.</summary>
public sealed record SignedRequestFacts(
    string Method, string Authority, string? Path, string? Query, string? ContentType, string? ContentDigest,
    byte[] BodySha256, string SignatureInput, string Signature);

/// <summary>A signature that meets the profile; nothing about it is verified yet.</summary>
public sealed record ParsedSignature(
    Guid KeyId, string Nonce, long Created, long? Expires, byte[] Signature, byte[] SignatureBase,
    bool CoversContentDigest)
{
    private const long MaxAgeSeconds = 300;
    private const long MaxSkewSeconds = 60;

    /// <summary>Whether the signature is acceptable at <paramref name="now"/> (Unix seconds).</summary>
    /// <remarks>expires can only shorten the window.</remarks>
    public bool IsCurrent(long now)
        => Created >= now - MaxAgeSeconds && Created <= now + MaxSkewSeconds && (Expires is null || now <= Expires);

    /// <summary>The last moment <see cref="IsCurrent"/> can hold: the nonce must be remembered until then.</summary>
    public DateTimeOffset NonceExpiresAt => DateTimeOffset.FromUnixTimeSeconds(Created + MaxAgeSeconds);
}

/// <summary>The application profile of RFC 9421 §1.4 (ADR-037 §3).</summary>
public static class SignatureProfile
{
    public const string Tag = "apikeymgmt-v1";

    private const int MinNonceLength = 22;
    private const int MaxNonceLength = 128;
    private const int MaxMethodLength = 32;
    private const int MaxAuthorityLength = 261;
    private const int MaxTargetLength = 8192;
    private const int MaxContentTypeLength = 1024;

    private const string ContentTypeComponent = "content-type";
    private const string ContentDigestComponent = "content-digest";

    private static readonly string[] AlwaysRequired = ["@method", "@authority", "@path", "@query"];
    private static readonly byte[] EmptyContentHash = SHA256.HashData([]);

    public static bool TryParse(SignedRequestFacts facts, out ParsedSignature? parsed)
    {
        parsed = null;
        if (!StructuredFields.TryParseDictionary(facts.SignatureInput, out var inputs)
            || !StructuredFields.TryParseDictionary(facts.Signature, out var signatures)
            // Signature-Input 的成員一律是 inner list（RFC 9421 §4.1）。
            || inputs.Any(m => m.Value.Items is null))
        {
            return false;
        }

        // 其他應用的簽章忽略；帶本 tag 的必須恰有一個。
        var ours = inputs.Where(m => m.Value.Parameters.Any(p => p.Key == "tag" && p.Value is Tag)).ToList();
        if (ours.Count != 1)
            return false;
        var (label, input) = ours[0];

        if (signatures.FirstOrDefault(m => m.Key == label).Value?.Value
            is not byte[] { Length: SignaturePublicKey.SignatureLength } signature)
        {
            return false;
        }

        long? created = null, expires = null;
        string? nonce = null, keyId = null;
        foreach (var (name, value) in input.Parameters)
        {
            switch (name, value)
            {
                case ("created", long number) when number >= 0:
                    created = number;
                    break;
                case ("expires", long number) when number >= 0:
                    expires = number;
                    break;
                case ("nonce", string text):
                    nonce = text;
                    break;
                case ("keyid", string text):
                    keyId = text;
                    break;
                case ("tag", Tag):
                    break;
                case ("alg", SignaturePublicKey.Algorithm):
                    break;
                default:
                    return false;
            }
        }

        if (created is null || !IsNonce(nonce) || !Guid.TryParseExact(keyId, "D", out var id))
            return false;

        if (Components(facts, input.Items!) is not { } components)
            return false;

        parsed = new ParsedSignature(
            id, nonce!, created.Value, expires, signature,
            Encoding.ASCII.GetBytes(SignatureBase.Build(components, input.Parameters)),
            components.Any(c => c.Name == ContentDigestComponent));
        return true;
    }

    /// <summary>
    /// RFC 9421 §2.2.3: lower case, without the default port. The profile is https only, so that port is 443;
    /// every other port stays. Null when the value is not an authority.
    /// </summary>
    public static string? NormalizeAuthority(string authority)
    {
        if (authority.Length > MaxAuthorityLength
            || !authority.All(c => char.IsAsciiLetterOrDigit(c) || "-._~!$&'()*+,;=%:[]".Contains(c, StringComparison.Ordinal)))
        {
            return null;
        }

        var normalized = authority.ToLowerInvariant();
        if (normalized.EndsWith(":443", StringComparison.Ordinal))
            normalized = normalized[..^4];

        return normalized.Length == 0 || normalized[0] == ':' ? null : normalized;
    }

    /// <summary>The signed Content-Digest must carry a sha-256 equal to the gateway's own hash (RFC 9530).</summary>
    public static bool MatchesContentDigest(string? header, byte[] bodySha256)
        => StructuredFields.TryParseDictionary(header, out var digests)
            && digests.FirstOrDefault(d => d.Key == "sha-256").Value?.Value is byte[] digest
            && CryptographicOperations.FixedTimeEquals(digest, bodySha256);

    private static bool IsNonce(string? nonce)
        => nonce is { Length: >= MinNonceLength and <= MaxNonceLength }
            && nonce.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <returns>Null when a component is unknown, repeated, missing or has no acceptable value.</returns>
    private static List<(string Name, string Value)>? Components(SignedRequestFacts facts, IReadOnlyList<SfItem> items)
    {
        var components = new List<(string Name, string Value)>(items.Count);
        foreach (var item in items)
        {
            if (item.Value is not string name || item.Parameters.Count > 0 || components.Any(c => c.Name == name))
                return null;

            var value = name switch
            {
                "@method" => Token(facts.Method),
                "@authority" => NormalizeAuthority(facts.Authority),
                "@path" => PathValue(facts.Path),
                "@query" => QueryValue(facts.Query),
                ContentTypeComponent => Field(facts.ContentType, MaxContentTypeLength),
                ContentDigestComponent => Field(facts.ContentDigest, StructuredFields.MaxLength),
                _ => null,
            };
            if (value is null)
                return null;

            components.Add((name, value));
        }

        var hasContent = !facts.BodySha256.AsSpan().SequenceEqual(EmptyContentHash);
        bool Covered(string name) => components.Any(c => c.Name == name);

        return AlwaysRequired.All(Covered)
            && (!hasContent || (Covered(ContentTypeComponent) && Covered(ContentDigestComponent)))
                ? components
                : null;
    }

    // 簽章基底以換行分隔，任何元件值都不得含控制字元或非 ASCII。
    private static bool IsVisible(string value) => value.All(c => c is > ' ' and <= '~');

    private static string? Token(string method)
        => method is { Length: > 0 and <= MaxMethodLength }
            && method.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c, StringComparison.Ordinal))
                ? method
                : null;

    private static string? PathValue(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return "/";

        return path.Length <= MaxTargetLength && path[0] == '/' && IsVisible(path)
            && path.AsSpan().IndexOfAny('?', '#') < 0
                ? path
                : null;
    }

    private static string? QueryValue(string? query)
    {
        if (string.IsNullOrEmpty(query))
            return "?";

        return query.Length <= MaxTargetLength && query[0] == '?' && IsVisible(query) && !query.Contains('#')
            ? query
            : null;
    }

    private static string? Field(string? value, int maxLength)
    {
        var trimmed = value?.Trim(' ', '\t');

        return trimmed is { Length: > 0 } && trimmed.Length <= maxLength && trimmed.All(c => c is '\t' or (>= ' ' and <= '~'))
            ? trimmed
            : null;
    }
}
