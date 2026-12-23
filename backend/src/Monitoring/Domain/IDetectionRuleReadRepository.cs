using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.Monitoring.Domain;

public interface IDetectionRuleReadRepository
{
    Task<PageSlice<DetectionRule>> ListAsync(
        bool? isActive, PageRequest<Guid> page, CancellationToken cancel = default);
}
