namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>A signed-out token; only its hash is kept.</summary>
public class RevokedToken
{
    public byte[] Hash { get; init; } = [];

    /// <summary>The token's own expiry.</summary>
    public DateTimeOffset ExpiresAt { get; init; }
}
