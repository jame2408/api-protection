using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;

/// <param name="ApiKey">The full leaked key; when present it wins over <paramref name="KeyPrefix"/>.</param>
public record RevokeLeakedKeysCommand(string? KeyPrefix, string? ApiKey, Actor RevokedBy);
