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

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        TokenRejected, RoleDenied, CrossTenantDenied, CrossTenantAccess, ApiKeyRejected, SignatureRejected,
        ConsoleLoginSucceeded,
    };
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
}

public interface ISecurityEventRecorder
{
    /// <summary>Returns at once and never fails; under overload the event is dropped and counted.</summary>
    void Record(SecurityEvent securityEvent);
}
