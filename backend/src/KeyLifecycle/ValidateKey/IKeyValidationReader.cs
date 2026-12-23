using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>Everything one validation needs to know about a key, as of one moment.</summary>
/// <param name="Policy">Null when the key has no policy.</param>
/// <param name="SignatureRequired">Whether one of its scopes obliges a key to sign (ADR-037 §2).</param>
public sealed record KeyValidationView(ApiKey Key, AccessPolicyDecision? Policy, bool SignatureRequired);

/// <summary>
/// The validation hot path's only read: one round trip, never cached, so that a revocation counts from
/// the next request on. Across tenants, because the request names none.
/// </summary>
public interface IKeyValidationReader
{
    Task<KeyValidationView?> FindByHashAsync(string keyHash, string sourceIp, CancellationToken cancel = default);

    Task<KeyValidationView?> FindByIdAsync(Guid keyId, string sourceIp, CancellationToken cancel = default);
}
