using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.Queries;

public class KeyStatusQuery(IApiKeyRepository keyRepository) : IKeyStatusQuery
{
    public async Task<KeyStatusView?> GetStatusAsync(
        Guid keyId, string tenantId, CancellationToken cancel = default)
    {
        var key = await keyRepository.GetByIdAsync(keyId, tenantId, cancel);

        return key is null
            ? null
            : new KeyStatusView(key.ConsumerId, key.Status is ApiKeyStatus.Revoked or ApiKeyStatus.Expired);
    }
}
