using System.Text.Json;
using AwesomeAssertions;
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
        // 換行、控制字元與 Unicode 的行分隔字元都可能讓收集端切出第二筆。
        const string forged = "使用者 \"甲\"\n2030-01-01T00:00:00Z fail: forged\r\t\u0000\u001b\u0085\u2028\u2029end";
        formatter.Write(
            new LogEntry<string>(LogLevel.Warning, "test", default, forged, null, (state, _) => state),
            null, output);

        var line = output.ToString().TrimEnd('\r', '\n');
        line.Should().Contain("使用者 \\\"甲\\\"", "the people on call have to be able to read it");
        line.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029').Should().BeFalse();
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
