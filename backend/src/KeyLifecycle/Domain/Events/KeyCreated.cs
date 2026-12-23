using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain.Events;

public record KeyCreated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid KeyId,
    string ConsumerId,
    string TenantId,
    string Name,
    string Environment,
    IReadOnlyList<string> Scopes,
    string? KeyPrefix,
    DateTimeOffset ExpiresAt,
    Guid PolicyId,
    Guid? GrantId = null,
    string CredentialType = "Bearer",
    string? PublicKeyThumbprint = null
) : IDomainEvent;
