namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>Usage telemetry of one validation of an identified key.</summary>
public sealed record ValidationAttempt(
    Guid KeyId, string TenantId, string SourceIp, DateTimeOffset Timestamp, bool Success);

public interface IValidationTelemetry
{
    /// <summary>Fire-and-forget: never blocks and never throws; attempts may be dropped under load.</summary>
    void Record(ValidationAttempt attempt);
}
