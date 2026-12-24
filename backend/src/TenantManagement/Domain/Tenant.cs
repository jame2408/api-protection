using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain.Events;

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
    {
        var tenant = new Tenant(tenantId, name, now);
        tenant.AddDomainEvent(new TenantCreated(Guid.NewGuid(), now, tenantId, name));

        return tenant;
    }

    public Result<Tenant, Failure> Suspend(string? reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorReasonEmpty);
        if (reason.Length > InputLimits.MaxTextLength)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorReasonTooLong);

        if (Status != TenantStatus.Active)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.InvalidStateTransition);

        Status = TenantStatus.Suspended;
        SuspensionReason = reason.Trim();
        AddDomainEvent(new TenantSuspended(Guid.NewGuid(), now, Id, SuspensionReason));
        return this;
    }

    public Result<Tenant, Failure> Reactivate(DateTimeOffset now)
    {
        if (Status != TenantStatus.Suspended)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.InvalidStateTransition);

        Status = TenantStatus.Active;
        SuspensionReason = null;
        AddDomainEvent(new TenantReactivated(Guid.NewGuid(), now, Id));
        return this;
    }
}
