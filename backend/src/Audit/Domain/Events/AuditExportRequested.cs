using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.Domain.Events;

public record AuditExportRequested(
    Guid EventId,
    DateTimeOffset OccurredAt,
    DateTimeOffset TimeFrom,
    DateTimeOffset TimeTo,
    string Format
) : IDomainEvent;
