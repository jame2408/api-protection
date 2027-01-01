using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Scopes;
using ApiKeyManagement.KeyLifecycle.Signatures;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.CreateApiKey;

public class CreateApiKeyHandler(
    IConsumerValidator consumerValidator,
    IApiKeyRepository keyRepository,
    IScopeRegistry scopeRegistry,
    KeyGrantGuard grantGuard,
    CredentialRequirement credentialRequirement,
    IAccessPolicyService accessPolicyService,
    IApiKeyHasher keyHasher,
    IPlatformSettingsReader settings,
    TimeProvider clock
) : ICreateApiKeyHandler
{
    private const int MaxNameLength = 200;

    public async Task<Result<CreateApiKeyResponse, Failure>> HandleAsync(
        CreateApiKeyCommand command, CancellationToken cancel = default)
    {
        // 1. Validate tenant + consumer (I1)
        var validation = await consumerValidator.ValidateAsync(command.TenantId, command.ConsumerId, cancel);
        if (!validation.IsValid)
            return FailureProvider.CreateFailure(validation.ErrorCode!);

        // 名稱長度上限與欄位定義一致；缺漏的欄位在這裡是 null。
        if (string.IsNullOrWhiteSpace(command.Name) || command.Name.Length > MaxNameLength)
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ValidationErrorNameInvalid);
        if (!ApiKeyEnvironments.IsKnown(command.Environment))
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ValidationErrorEnvironmentInvalid);
        if (ApiKey.RefusedToAgent(command.ByAgent, command.Environment, command.CredentialType) is { } refused)
            return refused;

        // 2 之後的「先查後寫」在同一 Consumer + Environment 下序列化。
        return await keyRepository.InConsumerScopeAsync(
            command.TenantId, command.ConsumerId, command.Environment,
            () => CreateSerializedAsync(command, cancel),
            cancel);
    }

    private async Task<Result<CreateApiKeyResponse, Failure>> CreateSerializedAsync(
        CreateApiKeyCommand command, CancellationToken cancel)
    {
        // 2. Guard: active key count
        var activeCount = await keyRepository.CountActiveAsync(
            command.ConsumerId, command.Environment, command.TenantId, cancel);
        if (activeCount >= ApiKey.GetMaxActiveKeys())
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.KeyLimitExceeded);

        // 3. Guard: name uniqueness
        var nameExists = await keyRepository.ExistsNameAsync(
            command.Name, command.ConsumerId, command.Environment, command.TenantId, cancel);
        if (nameExists)
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.KeyNameDuplicate);

        // 4. Guard: scopes
        var scopes = ApiKey.RequireScopes(command.Scopes);
        if (scopes.IsFailure)
            return scopes.Error;

        var allScopesExist = await scopeRegistry.AllExistAsync(command.Scopes, cancel);
        if (!allScopesExist)
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ScopeNotFound);

        var grant = await grantGuard.CheckAsync(
            command.GrantId, command.TenantId, command.ConsumerId, command.Scopes, cancel);
        if (grant.IsFailure)
            return grant.Error;

        // 5. Guard: expiry
        var limits = await settings.ReadAsync(cancel);
        var expiry = ApiKey.RequireValidExpiry(
            command.ExpiresAt, clock.GetUtcNow(),
            command.Environment == ApiKeyEnvironments.Production
                ? limits.MaxKeyValidityDaysProduction
                : limits.MaxKeyValidityDaysSandbox);
        if (expiry.IsFailure)
            return expiry.Error;

        var credential = await credentialRequirement.ResolveAsync(
            command.TenantId, command.CredentialType, command.PublicKey, command.Scopes, cancel);
        if (credential.IsFailure)
            return credential.Error;
        // 省略類型時到這裡才知道實際類型；此前沒有寫入任何資料。
        if (ApiKey.RefusedToAgent(command.ByAgent, command.Environment, credential.Value.Type) is { } refused)
            return refused;

        // 6. Create AccessPolicy (I2) — gets policyId before creating key
        var keyId = Guid.NewGuid();
        var policy = await accessPolicyService.CreateDefaultPolicyAsync(
            keyId, command.TenantId, cancel);
        if (policy.ErrorCode is not null)
            return FailureProvider.CreateFailure(policy.ErrorCode);

        // 7. Create ApiKey aggregate
        ApiKey apiKey;
        string? rawKey = null;
        if (credential.Value.Type == CredentialType.Signature)
        {
            apiKey = ApiKey.CreateSigned(
                command.ConsumerId,
                command.TenantId,
                command.Name,
                command.Environment,
                command.Scopes,
                command.ExpiresAt,
                policy.PolicyId!.Value,
                credential.Value.Spki!,
                credential.Value.Thumbprint!,
                keyId,
                grant.Value);
        }
        else
        {
            (apiKey, rawKey) = ApiKey.Create(
                command.ConsumerId,
                command.TenantId,
                command.Name,
                command.Environment,
                command.Scopes,
                command.ExpiresAt,
                policy.PolicyId!.Value,
                keyHasher,
                keyId,
                grant.Value);
        }

        // 8. Persist — key 與 policy 在同一次提交。
        await keyRepository.SaveAsync(apiKey, cancel);

        return new CreateApiKeyResponse(
            KeyId: apiKey.Id,
            ConsumerId: apiKey.ConsumerId,
            TenantId: apiKey.TenantId,
            Name: apiKey.Name,
            KeyPrefix: apiKey.KeyPrefix,
            // Display-safe suffix for identifying the key after rawKey is shown once (api-spec.md §2.2).
            TruncatedKey: rawKey is null ? null : "..." + rawKey[^4..],
            RawKey: rawKey,
            Environment: apiKey.Environment,
            Scopes: apiKey.Scopes,
            LifecycleStatus: apiKey.Status,
            PolicyId: apiKey.PolicyId,
            CreatedAt: apiKey.CreatedAt,
            ExpiresAt: apiKey.ExpiresAt,
            CredentialType: apiKey.CredentialType,
            PublicKeyThumbprint: apiKey.PublicKeyThumbprint,
            Algorithm: apiKey.CredentialType == CredentialType.Signature ? SignaturePublicKey.Algorithm : null);
    }
}
