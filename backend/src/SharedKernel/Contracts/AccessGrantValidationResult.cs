namespace ApiKeyManagement.SharedKernel.Contracts;

public record AccessGrantValidationResult(bool IsValid, string? ErrorCode = null)
{
    public static AccessGrantValidationResult Valid() => new(true);

    public static AccessGrantValidationResult Invalid(string errorCode)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
            throw new ArgumentException("Error code is required.", nameof(errorCode));

        return new AccessGrantValidationResult(false, errorCode);
    }
}
