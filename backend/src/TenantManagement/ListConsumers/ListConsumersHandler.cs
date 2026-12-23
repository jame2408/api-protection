using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.ListConsumers;

public class ListConsumersHandler(IConsumerReadRepository repository) : IListConsumersHandler
{
    public async Task<Result<Page<ConsumerView>, Failure>> HandleAsync(
        ListConsumersQuery query, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<string>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await repository.ListAsync(query.TenantId, request.Value, cancel);

        return request.Value.ToPage(slice, c => new PageCursor<string>(c.CreatedAt, c.Id), ConsumerView.From);
    }
}
