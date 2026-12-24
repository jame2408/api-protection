using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.UpdateConsumer;

public class UpdateConsumerHandler(IConsumerRepository repository, TimeProvider clock) : IUpdateConsumerHandler
{
    public async Task<Result<UpdateConsumerResponse, Failure>> HandleAsync(
        UpdateConsumerCommand command, CancellationToken cancel = default)
    {
        var consumer = await repository.GetAsync(command.ConsumerId, command.TenantId, cancel);

        if (consumer is null)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.NotFound);

        var name = EntityName.Normalize(command.Name);
        if (name.IsFailure)
            return name.Error;

        if (await repository.ExistsByNameAsync(name.Value, command.TenantId, consumer.Id, cancel))
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ConsumerNameDuplicate);

        var updated = consumer.Update(name.Value, command.Description, clock.GetUtcNow());
        if (updated.IsFailure)
            return updated.Error;

        await repository.SaveChangesAsync(cancel);

        return new UpdateConsumerResponse(
            consumer.Id, consumer.TenantId, consumer.Name, consumer.Description, consumer.CreatedAt);
    }
}
