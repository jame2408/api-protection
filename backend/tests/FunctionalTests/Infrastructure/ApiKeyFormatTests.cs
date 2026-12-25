using System.Text.RegularExpressions;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.KeyLifecycle.Domain;
using AwesomeAssertions;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>The wire format secret scanners and clients rely on (api-spec §3.2.9).</summary>
public class ApiKeyFormatTests
{
    private static readonly HmacApiKeyHasher Hasher = new(Options.Create(
        new ApiKeyHashingOptions { Pepper = Convert.ToBase64String("functional-test-pepper-32bytes!!"u8) }));

    [Fact]
    public void ANewKey_HasA160BitRandomBody()
    {
        var (_, rawKey) = ApiKey.Create(
            "consumer", "tenant-a", "name", "Production", ["orders:read"],
            DateTimeOffset.UtcNow.AddDays(1), Guid.NewGuid(), Hasher);

        rawKey.Should().MatchRegex(new Regex("^apk_tenanta_prod_[0-9a-f]{40}_[0-9a-f]{4}$"));
        ApiKeyFormat.IsWellFormed(rawKey).Should().BeTrue();
    }

    [Theory]
    [InlineData(32, false)]
    [InlineData(39, false)]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public void OnlyTheCurrentBodyLength_IsWellFormed(int length, bool expected)
    {
        var body = $"apk_tenanta_prod_{new string('a', length)}";

        ApiKeyFormat.IsWellFormed($"{body}_{ApiKeyFormat.ComputeChecksum(body)}").Should().Be(expected);
    }
}
