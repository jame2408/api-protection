using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain.Events;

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
    {
        var consumer = new Consumer(consumerId, tenantId, name, description ?? string.Empty, now);
        consumer.AddDomainEvent(new ConsumerRegistered(
            Guid.NewGuid(), now, consumerId, tenantId, name, consumer.Description));

        return consumer;
    }

    /// <summary>Full replacement (api-spec.md §3.1.8): a missing description is rejected, not kept.</summary>
    public Result<Consumer, Failure> Update(string name, string? description, DateTimeOffset now)
    {
        if (description is null)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorDescriptionRequired);
        if (description.Length > InputLimits.MaxTextLength)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorDescriptionTooLong);

        var before = new ConsumerDetails(Name, Description);
        Name = name;
        Description = description;
        AddDomainEvent(new ConsumerUpdated(Guid.NewGuid(), now, Id, before, new ConsumerDetails(name, description)));
        return this;
    }
}
