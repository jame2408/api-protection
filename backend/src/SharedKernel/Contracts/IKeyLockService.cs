using System.Text.Json;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>Input of the I6 LockKey call (context-integration-spec §4.6).</summary>
public sealed record KeyLockRequest(
    string TenantId,
    Guid KeyId,
    string RuleId,
    string Severity,
    string Reason,
    DateTimeOffset DetectedAt,
    JsonElement Evidence);

/// <summary>Every outcome here means there is nothing left to retry.</summary>
public enum KeyLockOutcome
{
    Locked,

    /// <summary>Already locked, suspended or in a terminal state.</summary>
    AlreadyInactive,
    KeyNotFound,

    /// <summary>Not locked: a rotating key stays usable until revoked by hand.</summary>
    KeyRotating,
}

public static class KeyLockFailureCodes
{
    public const string Unavailable = "KEY_LOCK_UNAVAILABLE";
}

/// <summary>Synchronous cross-BC lock command; a failure is retriable.</summary>
public interface IKeyLockService
{
    Task<Result<KeyLockOutcome, Failure>> LockAsync(KeyLockRequest request, CancellationToken cancel = default);
}
