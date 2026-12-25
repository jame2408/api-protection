using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Outside Development the console log is one JSON object per entry, stamped in UTC.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class ConsoleLogFormatTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task OutsideDevelopment_AnEntryIsOneLineOfJson_WhateverItCarries(string environment)
    {
        await using var host = fixture.Factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        var name = host.Services.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value.FormatterName;

        name.Should().Be(ConsoleFormatterNames.Json);

        var formatter = host.Services.GetServices<ConsoleFormatter>().Single(f => f.Name == name);
        using var output = new StringWriter();
        const string forged = "caller\n2030-01-01T00:00:00Z fail: forged entry";
        formatter.Write(
            new LogEntry<string>(LogLevel.Warning, "test", default, forged, null, (state, _) => state),
            null, output);

        var line = output.ToString().TrimEnd('\r', '\n');
        line.Should().NotContain("\n").And.NotContain("\r");
        using var entry = JsonDocument.Parse(line);
        entry.RootElement.GetProperty("Message").GetString().Should().Be(forged);
        entry.RootElement.GetProperty("Timestamp").GetString()
            .Should().MatchRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$");
    }

    [Fact]
    public void InDevelopment_TheLogStaysReadable()
        => fixture.Factory.Services.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value.FormatterName
            .Should().NotBe(ConsoleFormatterNames.Json);
}
