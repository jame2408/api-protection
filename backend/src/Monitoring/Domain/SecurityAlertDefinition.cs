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
        new("KEY_GUESSING", "猜測金鑰", SecurityEventTypes.ApiKeyRejected,
            ["KEY_NOT_FOUND", "KEY_FORMAT_INVALID", Overflow], AlertTargetKind.SourceIp, Severity.High, 50, 5),
        new("TOKEN_FORGERY", "偽造登入權杖", SecurityEventTypes.TokenRejected,
            ["invalid_signature", "invalid_claims", "invalid", Overflow], AlertTargetKind.SourceIp, Severity.High,
            20, 5),
        new("CROSS_TENANT_ATTEMPT", "嘗試跨租戶存取", SecurityEventTypes.CrossTenantDenied,
            ["tenant", Overflow], AlertTargetKind.Subject, Severity.High, 1, 5),
        new("REVOKED_KEY_USED", "使用已撤銷的金鑰", SecurityEventTypes.ApiKeyRejected,
            ["KEY_REVOKED"], AlertTargetKind.Key, Severity.Medium, 10, 60),
        // 權杖驗證過才會走到作廢名單，所以一定有使用者；overflow 分不出原因，不計入。
        new("REVOKED_TOKEN_USED", "使用已登出的權杖", SecurityEventTypes.TokenRejected,
            ["revoked", "signed_out"], AlertTargetKind.Subject, Severity.High, 3, 60),
    ];

    public static SecurityAlertDefinition? Find(string? type) => All.FirstOrDefault(d => d.Type == type);
}
