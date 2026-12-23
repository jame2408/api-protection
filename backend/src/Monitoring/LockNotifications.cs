using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.Monitoring;

/// <summary>Notifications about an automatic lock that did not happen.</summary>
internal static class LockNotifications
{
    public static Notification TargetNotFound(KeyLockRequest request)
        => Problem(request, "Medium", "Lock target not found", "The key to lock does not exist.");

    public static Notification KeyRotating(KeyLockRequest request)
        => Problem(
            request, "Critical", "Rotating key was not locked",
            "The old key stays usable until its grace period ends; revoke it manually.");

    public static Notification RetriesExhausted(KeyLockRequest request)
        => Problem(
            request, "Critical", "Automatic key lock failed",
            "The key is still usable; the lock is queued for retry.");

    private static Notification Problem(KeyLockRequest request, string severity, string subject, string message)
        => new(
            request.TenantId,
            subject,
            $"Key {request.KeyId}: {message}",
            new Dictionary<string, string>
            {
                ["keyId"] = request.KeyId.ToString(),
                ["severity"] = severity,
                ["recipientRole"] = "SecurityAdmin",
            });
}
