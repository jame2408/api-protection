namespace ApiKeyManagement.SharedKernel.Domain;

/// <summary>Roles held by services, not people (api-spec.md §2.1). Each new one may call a single endpoint.</summary>
public static class MachineRoles
{
    public const string KeyValidator = "KeyValidator";
    public const string LeakReporter = "LeakReporter";
    public const string KeyLocker = "KeyLocker";

    /// <summary>The former single role, equal to all three; accepted until <c>Jwt:AcceptLegacySystemRole</c> is off.</summary>
    public const string LegacySystem = "System";

    public static IReadOnlyList<string> All { get; } = [KeyValidator, LeakReporter, KeyLocker, LegacySystem];
}
