using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>
/// ADR-035 §4: Key Lifecycle revokes every non-terminal key of a grant. The changes are committed
/// with the caller's unit of work, so grant and keys change together or not at all.
/// </summary>
public interface IGrantedKeyRevoker
{
    Task RevokeByGrantAsync(
        Guid grantId, string tenantId, string reason, Actor actor, CancellationToken cancel = default);
}
