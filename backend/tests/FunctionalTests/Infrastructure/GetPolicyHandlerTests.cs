using ApiKeyManagement.AccessPolicy;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.AccessPolicy.GetPolicy;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using AccessPolicyEntity = ApiKeyManagement.AccessPolicy.Domain.AccessPolicy;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>api-spec.md §3.3.1 NOT_FOUND, which no .feature scenario exercises.</summary>
public class GetPolicyHandlerTests
{
    [Fact]
    public async Task GetPolicy_OfAnUnknownKey_IsNotFound()
    {
        var handler = new GetPolicyHandler(new NoPolicies(), new NoKeys());

        var result = await handler.HandleAsync(new GetPolicyQuery("tenant", Guid.NewGuid(), null));

        result.Error.Code.Should().Be(PolicyFailureCodes.PolicyNotFound);
    }

    private sealed class NoKeys : IKeyStatusQuery
    {
        public Task<KeyStatusView?> GetStatusAsync(Guid keyId, string tenantId, CancellationToken cancel = default)
            => Task.FromResult<KeyStatusView?>(null);
    }

    private sealed class NoPolicies : IAccessPolicyRepository
    {
        public Task<AccessPolicyEntity?> ReadByKeyIdAsync(
            Guid keyId, string tenantId, CancellationToken cancel = default)
            => Task.FromResult<AccessPolicyEntity?>(null);

        public void Add(AccessPolicyEntity policy) => throw new NotSupportedException();

        public Task<AccessPolicyEntity?> GetByKeyIdAsync(
            Guid keyId, string tenantId, CancellationToken cancel = default) => throw new NotSupportedException();

        public Task SaveChangesAsync(CancellationToken cancel = default) => throw new NotSupportedException();

        public Task<bool> ExistsForKeyAsync(Guid keyId, CancellationToken cancel = default)
            => throw new NotSupportedException();
    }
}
