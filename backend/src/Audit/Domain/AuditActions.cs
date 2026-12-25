namespace ApiKeyManagement.Audit.Domain;

/// <summary>Wire values of AuditAction (audit-compliance.md §2).</summary>
public static class AuditActions
{
    public const string KeyCreated = "KEY_CREATED";
    public const string KeyRotationInitiated = "KEY_ROTATION_INITIATED";
    public const string KeyGracePeriodExpired = "KEY_GRACE_PERIOD_EXPIRED";
    public const string KeyRevoked = "KEY_REVOKED";
    public const string KeyExpired = "KEY_EXPIRED";
    public const string KeyLocked = "KEY_LOCKED";
    public const string KeyUnlocked = "KEY_UNLOCKED";
    public const string KeySuspended = "KEY_SUSPENDED";
    public const string KeyResumed = "KEY_RESUMED";
    public const string PolicyCreated = "POLICY_CREATED";
    public const string PolicyUpdated = "POLICY_UPDATED";
    public const string TeamRegistered = "TEAM_REGISTERED";
    public const string TeamAdminsChanged = "TEAM_ADMINS_CHANGED";
    public const string TeamScopeRegistered = "TEAM_SCOPE_REGISTERED";
    public const string ScopeApproved = "SCOPE_APPROVED";
    public const string ScopeRejected = "SCOPE_REJECTED";
    public const string ScopeDisabled = "SCOPE_DISABLED";
    public const string ScopeOwnerChanged = "SCOPE_OWNER_CHANGED";
    public const string ScopeSignatureRequirementChanged = "SCOPE_SIGNATURE_REQUIREMENT_CHANGED";
    public const string AccessRequested = "ACCESS_REQUESTED";
    public const string AccessApproved = "ACCESS_APPROVED";
    public const string AccessRejected = "ACCESS_REJECTED";
    public const string AccessGrantAmendmentRequested = "ACCESS_GRANT_AMENDMENT_REQUESTED";
    public const string AccessGrantAmended = "ACCESS_GRANT_AMENDED";
    public const string AccessGrantAmendmentRejected = "ACCESS_GRANT_AMENDMENT_REJECTED";
    public const string AccessGrantRevoked = "ACCESS_GRANT_REVOKED";
    public const string AnomalyDetected = "ANOMALY_DETECTED";
    public const string ImpossibleTravelDetected = "IMPOSSIBLE_TRAVEL_DETECTED";
    public const string TenantCreated = "TENANT_CREATED";
    public const string TenantSuspended = "TENANT_SUSPENDED";
    public const string TenantReactivated = "TENANT_REACTIVATED";
    public const string ConsumerRegistered = "CONSUMER_REGISTERED";
    public const string ConsumerUpdated = "CONSUMER_UPDATED";
    public const string DetectionRuleCreated = "DETECTION_RULE_CREATED";
    public const string DetectionRuleUpdated = "DETECTION_RULE_UPDATED";
    public const string DetectionRuleToggled = "DETECTION_RULE_TOGGLED";
    public const string AlertAcknowledged = "ALERT_ACKNOWLEDGED";
    public const string AlertResolved = "ALERT_RESOLVED";
    public const string AuditExportRequested = "AUDIT_EXPORT_REQUESTED";
    public const string PlatformSettingsChanged = "PLATFORM_SETTINGS_CHANGED";

    /// <summary>Written by the database function that deletes expired entries, not from an event.</summary>
    public const string AuditPurged = "AUDIT_PURGED";
    public const string SecurityAlertSettingsChanged = "SECURITY_ALERT_SETTINGS_CHANGED";
    public const string SecurityAlertAcknowledged = "SECURITY_ALERT_ACKNOWLEDGED";
    public const string SecurityAlertResolved = "SECURITY_ALERT_RESOLVED";
    public const string UserSignedOut = "USER_SIGNED_OUT";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        KeyCreated, KeyRotationInitiated, KeyGracePeriodExpired, KeyRevoked, KeyExpired, KeyLocked,
        KeyUnlocked, KeySuspended, KeyResumed, PolicyCreated, PolicyUpdated, AnomalyDetected,
        ImpossibleTravelDetected, TeamRegistered, TeamAdminsChanged,
        TeamScopeRegistered, ScopeApproved, ScopeRejected, ScopeOwnerChanged,
        AccessRequested, ScopeSignatureRequirementChanged,
        AccessApproved, AccessRejected,
        AccessGrantAmendmentRequested, AccessGrantAmended,
        AccessGrantAmendmentRejected, AccessGrantRevoked,
        ScopeDisabled, TenantCreated, TenantSuspended, TenantReactivated, ConsumerRegistered, ConsumerUpdated,
        DetectionRuleCreated, DetectionRuleUpdated, DetectionRuleToggled, AlertAcknowledged, AlertResolved,
        AuditExportRequested, PlatformSettingsChanged, AuditPurged,
        SecurityAlertSettingsChanged, SecurityAlertAcknowledged, SecurityAlertResolved,
        UserSignedOut,
    };
}
