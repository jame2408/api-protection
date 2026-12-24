using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>The dimension of the security event log an alert is raised about.</summary>
public enum AlertTargetKind { SourceIp, Subject, Key }

/// <summary>What one type of security event alert counts, and its defaults.</summary>
public sealed record SecurityAlertDefinition(
    string Type,
    string Title,
    string EventType,
    IReadOnlyList<string> Reasons,
    AlertTargetKind TargetKind,
    Severity Severity,
    int DefaultThreshold,
    int DefaultWindowMinutes)
{
    // 單一分鐘的不同組合超過上限後併成的一列（api-spec.md §3.8.1）：沒有來源，仍要計入。
    private const string Overflow = "overflow";

    public static IReadOnlyList<SecurityAlertDefinition> All { get; } =
    [
        new("KEY_GUESSING", "猜測 API 金鑰", SecurityEventTypes.ApiKeyRejected,
            ["KEY_NOT_FOUND", "KEY_FORMAT_INVALID", Overflow], AlertTargetKind.SourceIp, Severity.High, 50, 5),
        new("TOKEN_FORGERY", "偽造或竄改登入權杖", SecurityEventTypes.TokenRejected,
            ["invalid_signature", "invalid_claims", "invalid", Overflow], AlertTargetKind.SourceIp, Severity.High,
            20, 5),
        new("CROSS_TENANT_ATTEMPT", "嘗試存取其他租戶", SecurityEventTypes.CrossTenantDenied,
            ["tenant", Overflow], AlertTargetKind.Subject, Severity.High, 1, 5),
        new("REVOKED_KEY_USED", "已撤銷的金鑰仍在使用", SecurityEventTypes.ApiKeyRejected,
            ["KEY_REVOKED"], AlertTargetKind.Key, Severity.Medium, 10, 60),
    ];

    public static SecurityAlertDefinition? Find(string? type) => All.FirstOrDefault(d => d.Type == type);
}
