using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>The host itself refuses to start on unusable configuration.</summary>
[Collection(MessagingTestGroup.Name)]
public class StartupTests(MessagingFixture fixture)
{
    [Fact]
    public void Host_WithAShortSigningKey_DoesNotStart()
    {
        using var factory = fixture.Factory.WithWebHostBuilder(
            builder => builder.UseSetting("Jwt:SigningKey", "c2hvcnQ="));

        var start = () => factory.Services;

        start.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("Jwt:SigningKey");
    }

    [Theory]
    [InlineData("ForwardedHeaders:KnownNetworks:0", "10.0.0.0/33")]
    [InlineData("ForwardedHeaders:KnownNetworks:0", "10.0.0.5")]
    [InlineData("ForwardedHeaders:KnownNetworks:0", "not-a-network")]
    [InlineData("ForwardedHeaders:KnownNetworks:0", "")]
    // 漏寫索引的單一字串會被綁定忽略，等於靜默沒啟用。
    [InlineData("ForwardedHeaders:KnownNetworks", "10.0.0.0/8")]
    public void Host_WithAnInvalidKnownNetwork_DoesNotStart(string key, string value)
    {
        using var factory = fixture.Factory.WithWebHostBuilder(builder => builder.UseSetting(key, value));

        var start = () => factory.Services;

        start.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("ForwardedHeaders:KnownNetworks");
    }
}
