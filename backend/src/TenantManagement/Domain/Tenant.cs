using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain;

public enum TenantStatus { Active, Suspended }

public class Tenant : AggregateRoot<string>
{
    public string Name { get; private set; } = string.Empty;

    public TenantStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private Tenant() { }

    private Tenant(string tenantId, string name, DateTimeOffset createdAt) : base(tenantId)
    {
        Name = name;
        Status = TenantStatus.Active;
        CreatedAt = createdAt;
    }

    public static Tenant Create(string tenantId, string name, DateTimeOffset now)
        => new(tenantId, name, now);
}
