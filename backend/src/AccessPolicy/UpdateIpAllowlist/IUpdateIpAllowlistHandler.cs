using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;

public interface IUpdateIpAllowlistHandler
{
    Task<Result<UpdateIpAllowlistResponse, Failure>> HandleAsync(
        UpdateIpAllowlistCommand command, CancellationToken cancel = default);
}
