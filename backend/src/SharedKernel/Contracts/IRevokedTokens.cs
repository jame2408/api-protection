namespace ApiKeyManagement.SharedKernel.Contracts;

public enum TokenRefusal
{
    None,

    /// <summary>This very token was signed out.</summary>
    Revoked,

    /// <summary>An administrator signed its user out after it was issued.</summary>
    UserSignedOut,
}

public static class SignOutPolicy
{
    /// <summary>
    /// A person's token issued longer ago than this is refused, and a forced sign-out is kept at least as
    /// long: a token old enough to have outlived its record is never accepted.
    /// </summary>
    public static readonly TimeSpan MaxTokenAge = TimeSpan.FromDays(365);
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
    /// <param name="issuedAt">The token's <c>iat</c>, which authentication has required.</param>
    Task<TokenRefusal> CheckAsync(
        string token, string subject, DateTimeOffset issuedAt, CancellationToken cancel = default);
}
