namespace ApiKeyManagement.KeyLifecycle.Domain.Exceptions;

/// <summary>
/// Another writer changed the key between read and save. Nothing was persisted and nothing stays
/// tracked, so the caller may read again and retry.
/// </summary>
public sealed class KeyWriteConflictException(Guid keyId, Exception innerException)
    : Exception($"Key {keyId} was changed by another writer", innerException);
