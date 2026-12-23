using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.ListTenants;

public class ListTenantsHandler(ITenantReadRepository repository) : IListTenantsHandler
{
    public async Task<Result<Page<TenantView>, Failure>> HandleAsync(
        ListTenantsQuery query, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<string>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await repository.ListAsync(query.Filter, request.Value, cancel);

        return request.Value.ToPage(slice, t => new PageCursor<string>(t.CreatedAt, t.Id), TenantView.From);
    }
}
