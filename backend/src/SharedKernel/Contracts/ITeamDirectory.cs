namespace ApiKeyManagement.SharedKernel.Contracts;

public interface ITeamDirectory
{
    Task<IReadOnlyList<Guid>> ListTeamIdsAsync(string tenantId, CancellationToken cancel = default);

    /// <returns>Null when the consumer is not a team's.</returns>
    Task<Guid?> FindTeamIdByConsumerAsync(string tenantId, string consumerId, CancellationToken cancel = default);
}
