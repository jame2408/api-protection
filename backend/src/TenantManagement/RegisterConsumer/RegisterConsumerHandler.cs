using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.RegisterConsumer;

public class RegisterConsumerHandler(
    IConsumerRepository consumerRepository,
    TimeProvider clock
) : IRegisterConsumerHandler
{
    public async Task<Result<RegisterConsumerResponse, Failure>> HandleAsync(
        RegisterConsumerCommand command, CancellationToken cancel = default)
    {
        var name = EntityName.Normalize(command.Name);
        if (name.IsFailure)
            return name.Error;

        var consumer = Consumer.Create(
            Guid.NewGuid().ToString(), command.TenantId, name.Value, command.Description, clock.GetUtcNow());

        consumerRepository.Add(consumer);
        await consumerRepository.SaveChangesAsync(cancel);

        return new RegisterConsumerResponse(
            consumer.Id, consumer.TenantId, consumer.Name, consumer.Description, consumer.CreatedAt);
    }
}
