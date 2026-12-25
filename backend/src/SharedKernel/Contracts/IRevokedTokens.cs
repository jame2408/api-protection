namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>
/// Tokens signed out before their expiry, shared by every replica. A token is recognised by what was
/// signed, not by how its signature is spelled.
/// </summary>
public interface IRevokedTokens
{
    /// <param name="token">A token this request authenticated with.</param>
    Task RevokeAsync(string token, DateTimeOffset expiresAt, CancellationToken cancel = default);

    Task<bool> IsRevokedAsync(string token, CancellationToken cancel = default);
}
