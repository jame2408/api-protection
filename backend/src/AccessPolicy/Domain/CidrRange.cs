using System.Globalization;
using System.Net;
using System.Net.Sockets;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.Domain;

/// <summary>
/// A validated IPv4/IPv6 CIDR block in canonical text form. A bare address means that single host
/// (PRD §4.2), normalised to /32 or /128.
/// </summary>
public sealed record CidrRange
{
    private const int MinIpv4Prefix = 8;
    private const int MinIpv6Prefix = 16;

    public string Value { get; }

    private CidrRange(string value) => Value = value;

    public static Result<CidrRange, Failure> Parse(string? text)
    {
        var parts = (text ?? string.Empty).Split('/');
        if (parts.Length > 2 || !TryParseAddress(parts[0], out var address))
            return Invalid();

        var bits = address.GetAddressBytes().Length * 8;
        var prefix = bits;
        if (parts.Length == 2
            && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out prefix))
            return Invalid();

        // 0.0.0.0/0、::/0 另給專屬碼（INV-3）：不限制要用空集合表示。
        if (prefix == 0 && !HasHostBits(address, prefix))
            return FailureProvider.CreateFailure(PolicyFailureCodes.WildcardCidrForbidden);

        var minPrefix = address.AddressFamily == AddressFamily.InterNetwork ? MinIpv4Prefix : MinIpv6Prefix;
        if (prefix < minPrefix || prefix > bits || HasHostBits(address, prefix))
            return Invalid();

        return new CidrRange($"{address}/{prefix}");
    }

    public bool Contains(IPAddress address) => IPNetwork.Parse(Value).Contains(address);

    private static Failure Invalid()
        => FailureProvider.CreateFailure(PolicyFailureCodes.ValidationErrorCidrInvalid);

    private static bool TryParseAddress(string text, out IPAddress address)
    {
        if (!IPAddress.TryParse(text, out address!))
            return false;

        // IPAddress 接受 "10.1"、"010.0.0.1"（八進位）等寫法；IPv4 只收標準點分十進位。
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return address.ToString() == text;

        // zone id 與 IPv4-mapped 寫法永遠比對不到正規化後的來源位址。
        return !text.Contains('%', StringComparison.Ordinal) && !address.IsIPv4MappedToIPv6;
    }

    private static bool HasHostBits(IPAddress address, int prefix)
    {
        var bytes = address.GetAddressBytes();
        for (var bit = prefix; bit < bytes.Length * 8; bit++)
        {
            if ((bytes[bit / 8] & (0x80 >> (bit % 8))) != 0)
                return true;
        }

        return false;
    }
}
