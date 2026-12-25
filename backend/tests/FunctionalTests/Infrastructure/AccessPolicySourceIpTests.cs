using ApiKeyManagement.AccessPolicy.Domain;
using AwesomeAssertions;
using AccessPolicyEntity = ApiKeyManagement.AccessPolicy.Domain.AccessPolicy;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Allowlist matching cases that no .feature scenario exercises individually.</summary>
public class AccessPolicySourceIpTests
{
    [Theory]
    [InlineData("192.168.1.77", true)]
    [InlineData("::ffff:192.168.1.77", true)]
    [InlineData("2001:db8::1", true)]
    [InlineData("192.168.2.1", false)]
    [InlineData("2001:db9::1", false)]
    [InlineData("not-an-ip", false)]
    [InlineData(null, false)]
    public void AllowsSourceIp_WithAllowlist_MatchesByNetwork(string? sourceIp, bool expected)
    {
        var policy = AccessPolicyEntity.CreateDefault(Guid.NewGuid(), "tenant-A", DateTimeOffset.UnixEpoch);
        policy.UpdateIpAllowlist(
            [CidrRange.Parse("192.168.1.0/24").Value, CidrRange.Parse("2001:db8::/32").Value],
            DateTimeOffset.UnixEpoch);

        policy.AllowsSourceIp(sourceIp).Should().Be(expected);
    }
}
