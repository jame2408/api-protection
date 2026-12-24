using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>Everything one validation needs to know about a key, as of one moment.</summary>
/// <param name="Policy">Null when the key has no policy.</param>
/// <param name="SignatureRequired">Whether one of its scopes obliges a key to sign (ADR-037 §2).</param>
/// <param name="TenantBlocked">
/// The tenant is missing, or suspended while the platform setting stops a suspended tenant's keys.
/// </param>
public sealed record KeyValidationView(
    ApiKey Key, IAccessPolicyRules? Policy, bool SignatureRequired, bool TenantBlocked);

/// <summary>
/// The validation hot path's only read: one round trip, never cached, so that a revocation counts from
/// the next request on. Across tenants, because the request names none.
/// </summary>
public interface IKeyValidationReader
{
    Task<KeyValidationView?> FindByHashAsync(string keyHash, CancellationToken cancel = default);

    Task<KeyValidationView?> FindByIdAsync(Guid keyId, CancellationToken cancel = default);
}
