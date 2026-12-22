using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain;

/// <summary>Name rule shared by Tenant and Consumer: trimmed, non-empty, bounded by the column width.</summary>
public static class EntityName
{
    public const int MaxLength = 200;

    public static Result<string, Failure> Normalize(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorNameEmpty);

        if (trimmed.Length > MaxLength)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorNameTooLong);

        return trimmed;
    }
}
