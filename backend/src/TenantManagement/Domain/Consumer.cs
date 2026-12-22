using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain;

public class Consumer : AggregateRoot<string>
{
    public string TenantId { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    private Consumer() { }

    private Consumer(string consumerId, string tenantId, string name, string description, DateTimeOffset createdAt)
        : base(consumerId)
    {
        TenantId = tenantId;
        Name = name;
        Description = description;
        CreatedAt = createdAt;
    }

    public static Consumer Create(
        string consumerId, string tenantId, string name, string? description, DateTimeOffset now)
        => new(consumerId, tenantId, name, description ?? string.Empty, now);
}
