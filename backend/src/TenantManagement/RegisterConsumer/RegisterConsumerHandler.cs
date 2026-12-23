using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.RegisterConsumer;

public class RegisterConsumerHandler(
    ITenantRepository tenantRepository,
    IConsumerRepository consumerRepository,
    TimeProvider clock
) : IRegisterConsumerHandler
{
    public async Task<Result<RegisterConsumerResponse, Failure>> HandleAsync(
        RegisterConsumerCommand command, CancellationToken cancel = default)
    {
        var tenant = await tenantRepository.GetByIdAsync(command.TenantId, cancel);
        if (tenant is null)
            return FailureProvider.CreateFailure(ConsumerValidationFailureCodes.TenantNotFound);

        if (tenant.Status == TenantStatus.Suspended)
            return FailureProvider.CreateFailure(ConsumerValidationFailureCodes.TenantSuspended);

        var name = EntityName.Normalize(command.Name);
        if (name.IsFailure)
            return name.Error;

        if (command.Description?.Length > InputLimits.MaxTextLength)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ValidationErrorDescriptionTooLong);

        if (await consumerRepository.ExistsByNameAsync(name.Value, command.TenantId, cancel: cancel))
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.ConsumerNameDuplicate);

        var consumer = Consumer.Create(
            Guid.NewGuid().ToString(), command.TenantId, name.Value, command.Description, clock.GetUtcNow());

        consumerRepository.Add(consumer);
        await consumerRepository.SaveChangesAsync(cancel);

        return new RegisterConsumerResponse(
            consumer.Id, consumer.TenantId, consumer.Name, consumer.Description, consumer.CreatedAt);
    }
}
