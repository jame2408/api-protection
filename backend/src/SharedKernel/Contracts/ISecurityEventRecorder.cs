using System.Net;
using System.Net.Sockets;

namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>Wire values of the security event types.</summary>
public static class SecurityEventTypes
{
    public const string TokenRejected = "TOKEN_REJECTED";
    public const string RoleDenied = "ROLE_DENIED";
    public const string CrossTenantDenied = "CROSS_TENANT_DENIED";
    public const string CrossTenantAccess = "CROSS_TENANT_ACCESS";
    public const string ApiKeyRejected = "API_KEY_REJECTED";
    public const string SignatureRejected = "SIGNATURE_REJECTED";
    public const string ConsoleLoginSucceeded = "CONSOLE_LOGIN_SUCCEEDED";
    public const string RateLimited = "RATE_LIMITED";
    public const string ConsoleLogout = "CONSOLE_LOGOUT";

    /// <summary>Someone read records about other people; the reason says which.</summary>
    public const string AuditAccessed = "AUDIT_ACCESSED";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        TokenRejected, RoleDenied, CrossTenantDenied, CrossTenantAccess, ApiKeyRejected, SignatureRejected,
        ConsoleLoginSucceeded, RateLimited, ConsoleLogout,
        AuditAccessed,
    };
}

/// <summary>The one spelling of a source address, so that the same source is counted as one.</summary>
public static class SourceAddresses
{
    /// <summary>IPv4-mapped IPv6 as IPv4, and without a zone, which the sender chooses freely.</summary>
    public static string Canonical(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            return address.MapToIPv4().ToString();

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPAddress(address.GetAddressBytes()).ToString()
            : address.ToString();
    }

    /// <returns>Null when the text is not an address in the usual notation.</returns>
    public static string? Canonical(string? text)
    {
        // TryParse 也收「12345」這類簡寫；IPv4 只認四段寫法。
        return IPAddress.TryParse(text, out var address)
               && (address.AddressFamily == AddressFamily.InterNetworkV6 || text.Count(c => c == '.') == 3)
            ? Canonical(address)
            : null;
    }
}

/// <summary>
/// Something security staff may need to look back on. Never carries a token, key, hash or request
/// content, and <see cref="Subject"/> is only ever a verified identity.
/// </summary>
public sealed record SecurityEvent(string Type)
{
    public string? Reason { get; init; }
    public string? SourceIp { get; init; }
    public string? Subject { get; init; }
    public string? Role { get; init; }
    public string? TenantId { get; init; }
    public string? TargetTenantId { get; init; }
    public Guid? KeyId { get; init; }
    public string? Method { get; init; }

    /// <summary>The route pattern, never the requested path.</summary>
    public string? Route { get; init; }

    public string? UserAgent { get; init; }

    /// <summary>The AI agent acting for <see cref="Subject"/> (ADR-062); from a verified token only.</summary>
    public string? Agent { get; init; }
}

public interface ISecurityEventRecorder
{
    /// <summary>Returns at once and never fails; under overload the event is dropped and counted.</summary>
    void Record(SecurityEvent securityEvent);
}
