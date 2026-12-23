namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>A nonce already spent by an accepted signature (ADR-037 §6).</summary>
public class SignatureNonce
{
    public Guid KeyId { get; init; }
    public string Nonce { get; init; } = string.Empty;

    /// <summary>When the signature that spent it can no longer be accepted.</summary>
    public DateTimeOffset ExpiresAt { get; init; }
}
