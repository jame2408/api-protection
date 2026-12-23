using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.GetPolicy;

public interface IGetPolicyHandler
{
    Task<Result<GetPolicyResponse, Failure>> HandleAsync(GetPolicyQuery query, CancellationToken cancel = default);
}
