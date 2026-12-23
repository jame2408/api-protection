using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle.CreateApiKey;

public record CreateApiKeyCommand(
    string TenantId,
    string ConsumerId,
    string Name,
    string Environment,
    IReadOnlyList<string> Scopes,
    DateTimeOffset ExpiresAt,
    Guid? GrantId = null,
    CredentialType? CredentialType = null,
    string? PublicKey = null
);
