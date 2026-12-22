namespace ApiKeyManagement.Audit.Domain;

/// <summary>Wire values of AuditAction (audit-compliance.md §2).</summary>
public static class AuditActions
{
    public const string KeyCreated = "KEY_CREATED";
    public const string KeyRevoked = "KEY_REVOKED";
    public const string PolicyUpdated = "POLICY_UPDATED";
    public const string AnomalyDetected = "ANOMALY_DETECTED";
}
