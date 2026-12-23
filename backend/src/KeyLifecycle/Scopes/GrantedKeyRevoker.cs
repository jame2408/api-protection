using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Scopes;

public class GrantedKeyRevoker(IApiKeyRepository keys) : IGrantedKeyRevoker
{
    public async Task RevokeByGrantAsync(
        Guid grantId, string tenantId, string reason, Actor actor, CancellationToken cancel = default)
    {
        foreach (var key in await keys.GetNonTerminalByGrantAsync(grantId, tenantId, cancel))
        {
            // 與單把撤銷相同：輪替中的舊金鑰被撤銷時，後繼金鑰不再指向它（design-doc T6）。
            var successor = key.SuccessorKeyId is { } successorId
                ? await keys.GetByIdAsync(successorId, tenantId, cancel)
                : null;
            key.Revoke(reason, actor);
            successor?.ClearPredecessorLink();
        }
    }
}
