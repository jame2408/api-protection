using FluentAssertions;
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
}
