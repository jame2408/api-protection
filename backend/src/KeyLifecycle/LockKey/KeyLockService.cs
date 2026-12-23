using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.KeyLifecycle.LockKey;

/// <summary>I6 provider: adapts <see cref="ILockKeyHandler"/> to the SharedKernel contract.</summary>
public sealed partial class KeyLockService(
    ILockKeyHandler handler,
    ILogger<KeyLockService> logger) : IKeyLockService
{
    public async Task<Result<KeyLockOutcome, Failure>> LockAsync(
        KeyLockRequest request, CancellationToken cancel = default)
    {
        try
        {
            var result = await handler.HandleAsync(
                new LockKeyCommand(
                    request.TenantId, request.KeyId, request.RuleId, request.Severity, request.Reason,
                    request.DetectedAt, request.Evidence),
                cancel);

            if (result.IsSuccess)
                return KeyLockOutcome.Locked;

            return result.Error.Code switch
            {
                LockKeyFailureCodes.InvalidStateTransition => KeyLockOutcome.AlreadyInactive,
                LockKeyFailureCodes.KeyNotFound => KeyLockOutcome.KeyNotFound,
                LockKeyFailureCodes.KeyRotating => KeyLockOutcome.KeyRotating,
                _ => result.Error,
            };
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            LogUnavailable(logger, ex, request.KeyId);
            return FailureProvider.CreateFailure(KeyLockFailureCodes.Unavailable);
        }
    }

    [LoggerMessage(LogLevel.Error, "Locking key {KeyId} failed")]
    private static partial void LogUnavailable(ILogger logger, Exception exception, Guid keyId);
}
