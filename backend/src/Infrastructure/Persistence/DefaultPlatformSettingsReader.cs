using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.Infrastructure.Persistence;

// 由 w24-n 取代
public sealed class DefaultPlatformSettingsReader : IPlatformSettingsReader
{
    public Task<PlatformSettingsSnapshot> ReadAsync(CancellationToken cancel = default)
        => Task.FromResult(new PlatformSettingsSnapshot(7, true, 90));
}
