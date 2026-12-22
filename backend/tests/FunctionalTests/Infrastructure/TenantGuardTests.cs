using ApiKeyManagement.TenantManagement;
using ApiKeyManagement.TenantManagement.Domain;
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

    [Fact]
    public void NormalizeName_OverMaxLength_IsRejected()
        => EntityName.Normalize(new string('a', 201)).Error.Code
            .Should().Be(TenantManagementFailureCodes.ValidationErrorNameTooLong);
}
