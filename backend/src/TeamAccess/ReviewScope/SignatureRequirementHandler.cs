using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.ReviewScope;

public record SignatureRequirementCommand(string Scope, bool Required, bool Force);

public record SignatureRequirementView(string Name, bool RequiresSignature);

/// <summary>Either the new requirement, or what it would break and nothing was changed.</summary>
public record SignatureRequirementResponse(SignatureRequirementView? Changed, ScopeKeyImpact? InUse);

public interface ISignatureRequirementHandler
{
    Task<Result<SignatureRequirementResponse, Failure>> HandleAsync(
        SignatureRequirementCommand command, CancellationToken cancel = default);
}

public class SignatureRequirementHandler(
    ITeamRepository teams,
    IAccessGrantRepository grants,
    IScopeCatalog scopes,
    TimeProvider clock
) : ISignatureRequirementHandler
{
    /// <summary>Audit tenant of scopes nobody owns; tenant ids are GUIDs, so it names no real tenant.</summary>
    private const string PlatformTenantId = "platform";

    public Task<Result<SignatureRequirementResponse, Failure>> HandleAsync(
        SignatureRequirementCommand command, CancellationToken cancel = default)
        // 與歸屬變更共用鎖：稽核租戶取自目前的擁有者。
        => grants.InScopeOwnershipAsync(changing: true, () => ChangeAsync(command, cancel), cancel);

    private async Task<Result<SignatureRequirementResponse, Failure>> ChangeAsync(
        SignatureRequirementCommand command, CancellationToken cancel)
    {
        var scope = await scopes.FindAsync(command.Scope, cancel);
        if (scope is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeNotFound);
        if (scope.Status == ScopeStatus.Pending)
            return FailureProvider.CreateFailure(TeamFailureCodes.ScopeInvalidStateTransition);

        var view = new SignatureRequirementView(scope.Name, command.Required);
        if (scope.RequiresSignature == command.Required)
            return new SignatureRequirementResponse(view, InUse: null);

        if (command.Required && !command.Force)
        {
            var impact = await scopes.CountBearerKeysAsync(scope.Name, cancel);
            if (impact.Keys > 0)
                return new SignatureRequirementResponse(Changed: null, impact);
        }

        var owner = scope.OwnerTeamId is { } ownerId ? await teams.FindAsync(ownerId, cancel) : null;
        await scopes.SetSignatureRequirementAsync(
            scope.Name, command.Required, owner?.TenantId ?? PlatformTenantId, clock.GetUtcNow(), cancel);
        await teams.SaveChangesAsync(cancel);

        return new SignatureRequirementResponse(view, InUse: null);
    }
}
