using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TenantManagement;
using ApiKeyManagement.TenantManagement.Domain;
using ApiKeyManagement.TenantManagement.ReactivateTenant;
using ApiKeyManagement.TenantManagement.RegisterConsumer;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Guard cases that no .feature scenario exercises individually.</summary>
public class TenantGuardTests
{
    [Fact]
    public void NormalizeName_TrimsAndAcceptsMaxLength()
    {
        var name = new string('a', 200);

        EntityName.Normalize($"  {name} ").Value.Should().Be(name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void NormalizeName_Blank_IsRejected(string? name)
        => EntityName.Normalize(name).Error.Code.Should().Be(TenantManagementFailureCodes.ValidationErrorNameEmpty);

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Suspend_WithoutReason_IsRejected(string? reason)
    {
        var tenant = Tenant.Create("tenant-A", "tenant-A", DateTimeOffset.UnixEpoch);

        tenant.Suspend(reason, DateTimeOffset.UtcNow).Error.Code.Should().Be(TenantManagementFailureCodes.ValidationErrorReasonEmpty);
        tenant.Status.Should().Be(TenantStatus.Active);
    }

    [Fact]
    public async Task Reactivate_UnknownTenant_IsRejected()
    {
        var handler = new ReactivateTenantHandler(new EmptyTenantRepository(), TimeProvider.System);

        var result = await handler.HandleAsync(new ReactivateTenantCommand("tenant-X"));

        result.Error.Code.Should().Be(TenantManagementFailureCodes.NotFound);
    }

    [Fact]
    public async Task RegisterConsumer_UnknownTenant_IsRejected()
    {
        var handler = new RegisterConsumerHandler(
            new EmptyTenantRepository(), new UnreachableConsumerRepository(), TimeProvider.System);

        var result = await handler.HandleAsync(new RegisterConsumerCommand("tenant-X", "order-service", null));

        result.Error.Code.Should().Be(ConsumerValidationFailureCodes.TenantNotFound);
    }

    // 被擋下的請求不得碰到寫入端。
    private sealed class UnreachableConsumerRepository : IConsumerRepository
    {
        public void Add(Consumer consumer)
            => throw new InvalidOperationException("Add must not be reached.");

        public Task<bool> ExistsByNameAsync(
            string name, string tenantId, string? excludeConsumerId = null, CancellationToken cancel = default)
            => throw new InvalidOperationException("ExistsByName must not be reached.");

        public Task<Consumer?> GetAsync(string consumerId, string tenantId, CancellationToken cancel = default)
            => throw new InvalidOperationException("Get must not be reached.");

        public Task SaveChangesAsync(CancellationToken cancel = default)
            => throw new InvalidOperationException("SaveChanges must not be reached.");
    }

    private sealed class EmptyTenantRepository : ITenantRepository
    {
        public void Add(Tenant tenant)
        {
        }

        public Task<Tenant?> GetByIdAsync(string tenantId, CancellationToken cancel = default)
            => Task.FromResult<Tenant?>(null);

        public Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default)
            => Task.FromResult(false);

        public Task SaveChangesAsync(CancellationToken cancel = default)
            => Task.CompletedTask;
    }

    [Fact]
    public void UpdateConsumer_WithoutDescription_IsRejected()
    {
        var consumer = Consumer.Create("consumer-1", "tenant-A", "order-service", "old", DateTimeOffset.UnixEpoch);

        consumer.Update("renamed", null, DateTimeOffset.UtcNow).Error.Code
            .Should().Be(TenantManagementFailureCodes.ValidationErrorDescriptionRequired);
        consumer.Name.Should().Be("order-service");
    }

    [Fact]
    public void NormalizeName_OverMaxLength_IsRejected()
        => EntityName.Normalize(new string('a', 201)).Error.Code
            .Should().Be(TenantManagementFailureCodes.ValidationErrorNameTooLong);
}
