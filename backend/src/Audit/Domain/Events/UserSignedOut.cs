using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.Domain.Events;

public record UserSignedOut(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string TenantId,
    string Subject,
    DateTimeOffset RevokedBefore,
    string Reason
) : ITenantScopedEvent;
