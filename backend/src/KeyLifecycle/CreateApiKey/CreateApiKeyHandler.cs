using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.CreateApiKey;

public class CreateApiKeyHandler(
    IConsumerValidator consumerValidator,
    IApiKeyRepository keyRepository,
    IScopeRegistry scopeRegistry,
    IAccessPolicyService accessPolicyService,
    IApiKeyHasher keyHasher,
    TimeProvider clock
) : ICreateApiKeyHandler
{
    private const int MaxNameLength = 200;
    private const int MaxEnvironmentLength = 50;

    public async Task<Result<CreateApiKeyResponse, Failure>> HandleAsync(
        CreateApiKeyCommand command, CancellationToken cancel = default)
    {
        // 1. Validate tenant + consumer (I1)
        var validation = await consumerValidator.ValidateAsync(command.TenantId, command.ConsumerId, cancel);
        if (!validation.IsValid)
            return FailureProvider.CreateFailure(validation.ErrorCode!);

        // 長度上限與欄位定義一致；缺漏的欄位在這裡是 null。
        if (string.IsNullOrWhiteSpace(command.Name) || command.Name.Length > MaxNameLength)
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ValidationErrorNameInvalid);
        if (string.IsNullOrWhiteSpace(command.Environment) || command.Environment.Length > MaxEnvironmentLength)
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ValidationErrorEnvironmentInvalid);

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
        if (command.Scopes is not { Count: > 0 })
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ValidationErrorScopesEmpty);

        var allScopesExist = await scopeRegistry.AllExistAsync(command.Scopes, cancel);
        if (!allScopesExist)
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ScopeNotFound);

        // 5. Guard: expiry
        var now = clock.GetUtcNow();
        if (command.ExpiresAt <= now)
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ValidationErrorExpiresAtPast);
        if (command.ExpiresAt > now.AddDays(ApiKey.GetMaxValidityDays()))
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ExpiresAtExceedsMax);

        // 6. Create AccessPolicy (I2) — gets policyId before creating key
        var keyId = Guid.NewGuid();
        var policy = await accessPolicyService.CreateDefaultPolicyAsync(
            keyId, command.TenantId, cancel);
        if (policy.ErrorCode is not null)
            return FailureProvider.CreateFailure(policy.ErrorCode);

        // 7. Create ApiKey aggregate
        var (apiKey, rawKey) = ApiKey.Create(
            command.ConsumerId,
            command.TenantId,
            command.Name,
            command.Environment,
            command.Scopes,
            command.ExpiresAt,
            policy.PolicyId!.Value,
            keyHasher,
            keyId);

        // 8. Persist — key 與 policy 在同一次提交。
        await keyRepository.SaveAsync(apiKey, cancel);

        return new CreateApiKeyResponse(
            KeyId: apiKey.Id,
            ConsumerId: apiKey.ConsumerId,
            TenantId: apiKey.TenantId,
            Name: apiKey.Name,
            KeyPrefix: apiKey.KeyPrefix,
            // Display-safe suffix for identifying the key after rawKey is shown once (api-spec.md §2.2).
            TruncatedKey: "..." + rawKey[^4..],
            RawKey: rawKey,
            Environment: apiKey.Environment,
            Scopes: apiKey.Scopes,
            LifecycleStatus: apiKey.Status,
            PolicyId: apiKey.PolicyId,
            CreatedAt: apiKey.CreatedAt,
            ExpiresAt: apiKey.ExpiresAt);
    }
}
