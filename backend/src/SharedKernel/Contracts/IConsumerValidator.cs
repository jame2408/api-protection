namespace ApiKeyManagement.SharedKernel.Contracts;

/// <param name="TenantStatus">Set on success (integration spec I1); a string so consumers don't depend on the TM enum.</param>
public record ConsumerValidationResult(bool IsValid, string? ErrorCode = null, string? TenantStatus = null)
{
    public static ConsumerValidationResult Valid(string tenantStatus) => new(true, TenantStatus: tenantStatus);

    public static ConsumerValidationResult Invalid(string errorCode)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
            throw new ArgumentException("Error code is required.", nameof(errorCode));

        return new ConsumerValidationResult(false, errorCode);
    }
}

public interface IConsumerValidator
{
    Task<ConsumerValidationResult> ValidateAsync(string tenantId, string consumerId, CancellationToken cancel = default);
}
