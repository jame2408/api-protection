namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>Owner and terminal-state view of a key, for BCs that guard changes on it.</summary>
public record KeyStatusView(string ConsumerId, bool IsTerminal);

public interface IKeyStatusQuery
{
    /// <returns>Null when the tenant has no such key.</returns>
    Task<KeyStatusView?> GetStatusAsync(Guid keyId, string tenantId, CancellationToken cancel = default);
}
