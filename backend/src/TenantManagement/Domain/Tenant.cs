using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain;

public enum TenantStatus { Active, Suspended }

public class Tenant : AggregateRoot<string>
{
    public string Name { get; private set; } = string.Empty;

    public TenantStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? SuspensionReason { get; private set; }

    private Tenant() { }

    private Tenant(string tenantId, string name, DateTimeOffset createdAt) : base(tenantId)
    {
        Name = name;
        Status = TenantStatus.Active;
        CreatedAt = createdAt;
    }

    public static Tenant Create(string tenantId, string name, DateTimeOffset now)
        => new(tenantId, name, now);

    public Result<Tenant, Failure> Suspend(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorReasonEmpty);
        if (reason.Length > InputLimits.MaxTextLength)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorReasonTooLong);

        if (Status != TenantStatus.Active)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.InvalidStateTransition);

        Status = TenantStatus.Suspended;
        SuspensionReason = reason.Trim();
        return this;
    }

    public Result<Tenant, Failure> Reactivate()
    {
        if (Status != TenantStatus.Suspended)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.InvalidStateTransition);

        Status = TenantStatus.Active;
        SuspensionReason = null;
        return this;
    }
}
