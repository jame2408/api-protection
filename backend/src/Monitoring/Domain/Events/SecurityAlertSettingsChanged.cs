using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

public record AlertSettingsSnapshot(int CooldownMinutes, IReadOnlyList<SecurityAlertRule> Rules);

public record SecurityAlertSettingsChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string TenantId,
    AlertSettingsSnapshot Before,
    AlertSettingsSnapshot After
) : ITenantScopedEvent;
