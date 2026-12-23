namespace ApiKeyManagement.SharedKernel.Contracts;

public interface ITeamDirectory
{
    /// <returns>Null when the consumer is not a team's.</returns>
    Task<Guid?> FindTeamIdByConsumerAsync(string tenantId, string consumerId, CancellationToken cancel = default);
}
