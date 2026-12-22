using ApiKeyManagement.TenantManagement;
using ApiKeyManagement.TenantManagement.Domain;
using ApiKeyManagement.TenantManagement.ReactivateTenant;
using FluentAssertions;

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

        tenant.Suspend(reason).Error.Code.Should().Be(TenantManagementFailureCodes.ValidationErrorReasonEmpty);
        tenant.Status.Should().Be(TenantStatus.Active);
    }

    [Fact]
    public async Task Reactivate_UnknownTenant_IsRejected()
    {
        var handler = new ReactivateTenantHandler(new EmptyTenantRepository());

        var result = await handler.HandleAsync(new ReactivateTenantCommand("tenant-X"));

        result.Error.Code.Should().Be(TenantManagementFailureCodes.NotFound);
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
    public void NormalizeName_OverMaxLength_IsRejected()
        => EntityName.Normalize(new string('a', 201)).Error.Code
            .Should().Be(TenantManagementFailureCodes.ValidationErrorNameTooLong);
}
