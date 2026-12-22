using System.Text.Json.Serialization;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.Domain.Events;

/// <summary>Values of the changed fields only; unchanged ones are omitted from the payload.</summary>
public record PolicyChanges(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? IpAllowlist = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    RateLimitConfig? RateLimitConfig = null);

public record PolicyUpdated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PolicyId,
    Guid KeyId,
    IReadOnlyList<string> ChangedFields,
    PolicyChanges Before,
    PolicyChanges After) : IDomainEvent;
