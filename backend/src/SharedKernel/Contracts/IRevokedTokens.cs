namespace ApiKeyManagement.SharedKernel.Contracts;

public enum TokenRefusal
{
    None,

    /// <summary>This very token was signed out.</summary>
    Revoked,

    /// <summary>An administrator signed its user out after it was issued.</summary>
    UserSignedOut,
}

/// <summary>
/// Tokens signed out before their expiry, shared by every replica. A token is recognised by what was
/// signed, not by how its signature is spelled.
/// </summary>
public interface IRevokedTokens
{
    /// <param name="token">A token this request authenticated with.</param>
    Task RevokeAsync(string token, DateTimeOffset expiresAt, CancellationToken cancel = default);

    /// <summary>Whether the token is refused, for either reason, in one round trip.</summary>
    /// <param name="issuedAt">The token's <c>iat</c>; without one, any sign-out of the user refuses it.</param>
    Task<TokenRefusal> CheckAsync(
        string token, string subject, DateTimeOffset? issuedAt, CancellationToken cancel = default);
}
