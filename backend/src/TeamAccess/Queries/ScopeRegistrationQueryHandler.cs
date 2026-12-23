using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.Queries;

public record ListScopeRegistrationsQuery(ScopeRegistrationFilter Filter, int? PageSize, string? Cursor);

public record ScopeRegistrationView(
    string Name,
    ScopeStatus Status,
    Guid? OwnerTeamId,
    string? OwnerTeamName,
    string? OwnerTenantId,
    DateTimeOffset? CreatedAt,
    bool RequiresSignature);

public interface IScopeRegistrationQueryHandler
{
    Task<Result<Page<ScopeRegistrationView>, Failure>> ListAsync(
        ListScopeRegistrationsQuery query, CancellationToken cancel = default);
}

public class ScopeRegistrationQueryHandler(ITeamRepository teams, IScopeCatalog scopes) : IScopeRegistrationQueryHandler
{
    public async Task<Result<Page<ScopeRegistrationView>, Failure>> ListAsync(
        ListScopeRegistrationsQuery query, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<string>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await scopes.ListAsync(query.Filter, request.Value, cancel);
        var ownerIds = slice.Items.Where(s => s.OwnerTeamId != null).Select(s => s.OwnerTeamId!.Value)
            .Distinct().ToList();
        var owners = (await teams.ListByIdsAsync(ownerIds, cancel)).ToDictionary(t => t.Id);

        return request.Value.ToPage(
            slice,
            // 排序鍵只有名稱；游標的時間欄位用不到。
            s => new PageCursor<string>(default, s.Name),
            s =>
            {
                var owner = s.OwnerTeamId is { } id ? owners.GetValueOrDefault(id) : null;

                return new ScopeRegistrationView(
                    s.Name, s.Status, s.OwnerTeamId, owner?.Name, owner?.TenantId, s.CreatedAt, s.RequiresSignature);
            });
    }
}
