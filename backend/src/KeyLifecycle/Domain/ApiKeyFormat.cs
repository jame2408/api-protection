using System.Security.Cryptography;
using System.Text;

namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>
/// Wire format of a raw API key: <c>apk_{tenantAbbr}_{envAbbr}_{40 hex}_{4 hex checksum}</c>.
/// Generation and Layer 1 validation share this type so the checksum algorithm exists once.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "apk_";

    private const int RandomBodyLength = 40;
    private const int ChecksumLength = 4;

    public static string ComputeChecksum(string body) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))[..ChecksumLength].ToLowerInvariant();

    /// <summary>
    /// Parses from the tail: the tenant abbreviation may itself contain '_' or other characters,
    /// so the number of segments is not fixed.
    /// </summary>
    public static bool IsWellFormed(string rawKey)
    {
        if (!rawKey.StartsWith(Prefix, StringComparison.Ordinal) ||
            rawKey.Length < Prefix.Length + 1 + RandomBodyLength + 1 + ChecksumLength)
        {
            return false;
        }

        var checksumSeparator = rawKey.Length - ChecksumLength - 1;
        if (rawKey[checksumSeparator] != '_' || rawKey[checksumSeparator - RandomBodyLength - 1] != '_')
        {
            return false;
        }

        return rawKey.AsSpan(checksumSeparator + 1)
            .SequenceEqual(ComputeChecksum(rawKey[..checksumSeparator]));
    }
}
