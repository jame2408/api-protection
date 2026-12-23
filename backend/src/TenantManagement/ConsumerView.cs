using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement;

/// <summary>Wire shape of a consumer (api-spec.md §3.1.6 / §3.1.7).</summary>
public record ConsumerView(
    string ConsumerId, string TenantId, string Name, string Description, DateTimeOffset CreatedAt)
{
    public static ConsumerView From(Consumer consumer)
        => new(consumer.Id, consumer.TenantId, consumer.Name, consumer.Description, consumer.CreatedAt);
}
