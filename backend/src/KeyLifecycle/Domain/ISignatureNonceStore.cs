namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>Nonces spent by accepted signatures. It must not forget one early (ADR-037 §6).</summary>
public interface ISignatureNonceStore
{
    /// <returns>False when the key already spent the nonce; of concurrent callers exactly one gets true.</returns>
    Task<bool> TryUseAsync(
        Guid keyId, string nonce, DateTimeOffset expiresAt, CancellationToken cancel = default);

    Task<bool> IsUsedAsync(Guid keyId, string nonce, CancellationToken cancel = default);
}
