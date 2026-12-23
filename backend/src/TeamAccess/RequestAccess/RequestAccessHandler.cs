using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.RequestAccess;

public record RequestAccessCommand(
    string TenantId,
    Guid ConsumerTeamId,
    Guid ProviderTeamId,
    IReadOnlyList<string>? Scopes,
    string? Justification,
    Actor Actor);

public interface IRequestAccessHandler
{
    Task<Result<AccessGrantView, Failure>> HandleAsync(
        RequestAccessCommand command, CancellationToken cancel = default);
}

public class RequestAccessHandler(
    ITeamRepository teams,
    IAccessGrantRepository grants,
    IScopeCatalog scopeCatalog,
    TimeProvider clock
) : IRequestAccessHandler
{
    public async Task<Result<AccessGrantView, Failure>> HandleAsync(
        RequestAccessCommand command, CancellationToken cancel = default)
    {
        var consumer = await teams.GetByIdAsync(command.ConsumerTeamId, command.TenantId, cancel);
        if (consumer is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        if (!consumer.IsAdmin(command.Actor.Id))
            return FailureProvider.CreateFailure(TeamFailureCodes.Forbidden);

        var provider = await teams.GetByIdAsync(command.ProviderTeamId, command.TenantId, cancel);
        if (provider is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);
        if (provider.Id == consumer.Id)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ValidationErrorSelfRequest);

        var justification = AccessGrant.RequireJustification(command.Justification);
        if (justification.IsFailure)
            return justification.Error;

        var scopes = AccessGrant.RequireScopes(command.Scopes);
        if (scopes.IsFailure)
            return scopes.Error;

        var owned = await scopeCatalog.ListOwnedByAsync(provider.Id, cancel);
        if (scopes.Value.Except(owned, StringComparer.Ordinal).Any())
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ScopeNotOwnedByProvider);

        if (await grants.ExistsOpenAsync(provider.Id, consumer.Id, cancel))
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.AlreadyExists);

        var grant = AccessGrant.Request(provider, consumer, scopes.Value, justification.Value, clock.GetUtcNow());
        grants.Add(grant);
        await grants.SaveChangesAsync(cancel);

        return AccessGrantView.From(grant, provider, consumer, command.Actor.Id);
    }
}
