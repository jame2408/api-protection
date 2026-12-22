using ApiKeyManagement.Infrastructure.GeoIp;
using ApiKeyManagement.Monitoring.Domain;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public class ImpossibleTravelTests
{
    private static readonly ConfiguredGeoIpResolver Resolver = new(Options.Create(new GeoIpOptions
    {
        Networks =
        {
            new GeoIpNetwork { Cidr = "10.0.0.0/8", City = "Wide" },
            new GeoIpNetwork { Cidr = "10.1.0.0/16", City = "Narrow", Latitude = 10 },
        },
    }));

    [Theory]
    [InlineData("10.1.2.3", "Narrow")]
    [InlineData("10.2.0.1", "Wide")]
    [InlineData("192.0.2.1", null)]
    [InlineData("not-an-address", null)]
    public void Resolve_PicksTheMostSpecificConfiguredNetwork(string ip, string? city)
        => (Resolver.Resolve(ip)?.City).Should().Be(city);

    [Fact]
    public void Farthest_IgnoresRepeatedAndUnlocatableAddresses()
    {
        ImpossibleTravel.Farthest([Sample("10.1.0.1"), Sample("10.1.0.1")], Resolver).Should().BeNull();
        ImpossibleTravel.Farthest([Sample("10.1.0.1"), Sample("192.0.2.1")], Resolver).Should().BeNull();
    }

    private static UsageSample Sample(string ip) => new("tenant-A", ip, DateTimeOffset.UnixEpoch, Success: true);
}
