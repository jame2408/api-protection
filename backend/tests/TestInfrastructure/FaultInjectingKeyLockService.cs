using System.Collections.Concurrent;
using ApiKeyManagement.KeyLifecycle.LockKey;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TestInfrastructure;

/// <summary>Keys whose lock calls fail, and how often each was called.</summary>
public sealed class KeyLockFaults
{
    private readonly ConcurrentDictionary<Guid, int> _failing = new();

    public void Fail(Guid keyId) => _failing[keyId] = 0;

    public void Recover(Guid keyId) => _failing.TryRemove(keyId, out _);

    public int FailedCalls(Guid keyId) => _failing.GetValueOrDefault(keyId);

    public bool TryFail(Guid keyId)
    {
        if (!_failing.ContainsKey(keyId))
            return false;

        _failing.AddOrUpdate(keyId, 1, (_, calls) => calls + 1);
        return true;
    }
}

public sealed class FaultInjectingKeyLockService(KeyLockService inner, KeyLockFaults faults) : IKeyLockService
{
    public async Task<Result<KeyLockOutcome, Failure>> LockAsync(
        KeyLockRequest request, CancellationToken cancel = default)
        => faults.TryFail(request.KeyId)
            ? FailureProvider.CreateFailure(KeyLockFailureCodes.Unavailable)
            : await inner.LockAsync(request, cancel);
}
