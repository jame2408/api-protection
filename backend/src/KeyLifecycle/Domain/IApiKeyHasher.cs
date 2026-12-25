namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>
/// Computes the storage hash for a raw API key. Algorithm choice (HMAC-SHA256 + server-side
/// pepper) is an Infrastructure concern — see docs/adr/adr-017-key-hash-hmac-and-hotpath-contract.md.
/// New keys always use the current pepper; the previous one exists only while it is being replaced.
/// </summary>
public interface IApiKeyHasher
{
    /// <summary>Short one-way identifier of the current pepper, stored with each key.</summary>
    string PepperVersion { get; }

    bool HasPreviousPepper { get; }

    string ComputeHash(string rawKey);

    /// <summary>The hash under the previous pepper; null, without any work, when there is none.</summary>
    string? ComputePreviousHash(string rawKey);
}
