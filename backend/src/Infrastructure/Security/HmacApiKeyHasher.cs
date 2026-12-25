using System.Security.Cryptography;
using System.Text;
using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.Security;

/// <summary>
/// HMAC-SHA256 + server-side pepper key hasher. See docs/adr/adr-017-key-hash-hmac-and-hotpath-contract.md
/// Implementation Rule 3. Peppers are validated at construction time (fail-fast on missing/short config).
/// </summary>
public sealed class HmacApiKeyHasher : IApiKeyHasher
{
    private readonly byte[] _pepper;
    private readonly byte[]? _previousPepper;

    public HmacApiKeyHasher(IOptions<ApiKeyHashingOptions> options)
    {
        _pepper = Decode(options.Value.Pepper, nameof(ApiKeyHashingOptions.Pepper));
        // 空字串（例如環境變數留著沒填值）等於沒設。
        _previousPepper = string.IsNullOrWhiteSpace(options.Value.PreviousPepper)
            ? null
            : Decode(options.Value.PreviousPepper, nameof(ApiKeyHashingOptions.PreviousPepper));

        // 輸入不是 apk_ 開頭，不會和任何金鑰雜湊相同；pepper 有 256 bits，截短的輸出不能用來反推。
        PepperVersion = Convert.ToHexStringLower(
            HMACSHA256.HashData(_pepper, "apikeymgmt/pepper-version"u8).AsSpan(0, 8));
    }

    public string PepperVersion { get; }

    public bool HasPreviousPepper => _previousPepper is not null;

    public string ComputeHash(string rawKey) => Hash(_pepper, rawKey);

    public string? ComputePreviousHash(string rawKey)
        => _previousPepper is null ? null : Hash(_previousPepper, rawKey);

    private static string Hash(byte[] pepper, string rawKey)
        => Convert.ToBase64String(HMACSHA256.HashData(pepper, Encoding.UTF8.GetBytes(rawKey)));

    private static byte[] Decode(string pepperBase64, string name)
    {
        var pepper = new byte[pepperBase64.Length];

        return Convert.TryFromBase64String(pepperBase64, pepper, out var length) && length >= 32
            ? pepper[..length]
            : throw new InvalidOperationException(
                $"{ApiKeyHashingOptions.SectionName}:{name} must be Base64 of at least 32 bytes (ADR-017).");
    }
}
