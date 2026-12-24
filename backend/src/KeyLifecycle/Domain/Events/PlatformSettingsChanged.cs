using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain.Events;

public record PlatformSettingsChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string TenantId,
    PlatformSettingsSnapshot Before,
    PlatformSettingsSnapshot After
) : ITenantScopedEvent;
