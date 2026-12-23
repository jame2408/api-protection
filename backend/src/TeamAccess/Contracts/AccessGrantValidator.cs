using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.Contracts;

public class AccessGrantValidator(IAccessGrantRepository grants) : IAccessGrantValidator
{
    public async Task<AccessGrantValidationResult> ValidateAsync(
        Guid grantId, string tenantId, string consumerId, IReadOnlyCollection<string> requestedScopes,
        CancellationToken cancel = default)
    {
        var grant = await grants.FindAsync(grantId, tenantId, cancel);
        if (grant is null || grant.ConsumerId != consumerId)
            return AccessGrantValidationResult.Invalid(AccessGrantValidationFailureCodes.GrantNotFound);

        if (grant.Status != AccessGrantStatus.Active)
            return AccessGrantValidationResult.Invalid(AccessGrantValidationFailureCodes.GrantNotActive);

        return requestedScopes.Except(grant.Scopes, StringComparer.Ordinal).Any()
            ? AccessGrantValidationResult.Invalid(AccessGrantValidationFailureCodes.ScopeNotGranted)
            : AccessGrantValidationResult.Valid();
    }
}
