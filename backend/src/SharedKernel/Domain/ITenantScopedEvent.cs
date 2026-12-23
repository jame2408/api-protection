namespace ApiKeyManagement.SharedKernel.Domain;

/// <summary>An event whose aggregate belongs to no tenant, so the event itself names the audit tenant.</summary>
public interface ITenantScopedEvent : IDomainEvent
{
    string TenantId { get; }
}
