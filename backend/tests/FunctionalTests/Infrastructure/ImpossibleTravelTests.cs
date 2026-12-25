using ApiKeyManagement.Infrastructure.GeoIp;
using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;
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
    public async Task Farthest_IgnoresRepeatedAndUnlocatableAddresses()
    {
        (await FarthestAsync("10.1.0.1", "10.1.0.1")).Should().BeNull();
        (await FarthestAsync("10.1.0.1", "192.0.2.1")).Should().BeNull();
    }

    [Fact]
    public async Task Farthest_ComparesAcrossAnUnlocatableAddress()
    {
        var evidence = await FarthestAsync("10.1.0.1", "192.0.2.1", "10.2.0.1");

        evidence!.From.City.Should().Be("Narrow");
        evidence.To.City.Should().Be("Wide");
    }

    private static Task<TravelEvidence?> FarthestAsync(params string[] ips)
        => ImpossibleTravel.FarthestAsync(ips.Select(Sample).ToAsyncEnumerable(), Resolver);

    private static UsageSample Sample(string ip) => new("tenant-A", ip, DateTimeOffset.UnixEpoch, Success: true);
}
