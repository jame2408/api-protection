using ApiKeyManagement.Infrastructure;
using ApiKeyManagement.Infrastructure.Notifications;
using ApiKeyManagement.SharedKernel.Contracts;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>A misconfigured deployment stops at startup, naming the key and never its value.</summary>
public class StartupConfigurationTests
{
    private const string Key32 = "ZGV2ZWxvcG1lbnQtb25seS1wZXBwZXItMzJieXRlcyE=";

    private static readonly Dictionary<string, string?> Valid = new()
    {
        ["ConnectionStrings:Default"] = "Host=localhost;Database=db;Username=u",
        ["Redis:ConnectionString"] = "localhost:6379",
        ["RabbitMq:Host"] = "amqp://guest:guest@localhost:5672/",
        ["ApiKeyHashing:Pepper"] = Key32,
        ["Jwt:SigningKey"] = Key32,
    };

    [Fact]
    public void CompleteConfiguration_Passes()
    {
        var validate = () => RequiredConfiguration.Validate(Build(Valid));

        validate.Should().NotThrow();
    }

    [Theory]
    [InlineData("ConnectionStrings:Default", null)]
    [InlineData("ConnectionStrings:Default", "secret-not-a-connection-string")]
    [InlineData("ConnectionStrings:Default", "Database=secret")]
    [InlineData("Redis:ConnectionString", "  ")]
    [InlineData("Redis:ConnectionString", "localhost,secret=1")]
    [InlineData("RabbitMq:Host", null)]
    [InlineData("RabbitMq:Host", "secret-host")]
    [InlineData("RabbitMq:Host", "http://secret:5672/")]
    [InlineData("ApiKeyHashing:Pepper", null)]
    [InlineData("ApiKeyHashing:Pepper", "secret!!")]
    [InlineData("Jwt:SigningKey", "c2VjcmV0")]
    public void MissingOrUnusableValue_NamesTheKeyOnly(string key, string? value)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        var message = validate.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain(key);
        message.Should().NotContain("secret").And.NotContain("c2VjcmV0");
    }

    [Fact]
    public async Task WithoutAWebhook_StartupWarnsOnce_AndCriticalNotificationsAreErrors()
    {
        var log = new CapturingLoggerProvider();
        await using var services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(log))
            .AddNotifications(Build([]))
            .BuildServiceProvider();

        foreach (var hosted in services.GetServices<IHostedService>().OfType<BackgroundService>())
        {
            await hosted.StartAsync(CancellationToken.None);
            await hosted.ExecuteTask!;
        }
        var sender = services.GetRequiredService<INotificationSender>();
        await sender.SendAsync(Notification("Critical"));
        await sender.SendAsync(Notification("Medium"));

        log.Entries.Select(e => e.Level).Should().Equal(LogLevel.Warning, LogLevel.Error, LogLevel.Information);
        log.Entries[0].Message.Should().Contain("Notifications:WebhookUrl");
    }

    private static Notification Notification(string severity) => new(
        "tenant-A", "subject", "message", new Dictionary<string, string> { ["severity"] = severity });

    private static IConfiguration Build(IEnumerable<KeyValuePair<string, string?>> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));

        public void Dispose()
        {
        }
    }
}
