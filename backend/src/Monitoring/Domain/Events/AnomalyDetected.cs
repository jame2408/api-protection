using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

/// <summary>Payload per context-integration-spec §6.3; <paramref name="Window"/> is ISO 8601.</summary>
public sealed record AnomalyDetails(string Metric, double Threshold, double Actual, string Window);

public sealed record AnomalyDetected(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid AlertId,
    Guid KeyId,
    Guid RuleId,
    string RuleName,
    Severity Severity,
    AnomalyDetails Details
) : IDomainEvent;
