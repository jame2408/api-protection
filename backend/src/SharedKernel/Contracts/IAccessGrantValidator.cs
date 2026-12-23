namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>ADR-027 §2: Team Access answers whether a grant covers a key about to be issued.</summary>
public interface IAccessGrantValidator
{
    Task<AccessGrantValidationResult> ValidateAsync(
        Guid grantId,
        string tenantId,
        string consumerId,
        IReadOnlyCollection<string> requestedScopes,
        CancellationToken cancel = default);
}
