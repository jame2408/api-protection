using Microsoft.Extensions.Configuration;
using Npgsql;
using StackExchange.Redis;

namespace ApiKeyManagement.Infrastructure;

/// <summary>
/// Startup check of the settings the host cannot run without. Several of them are otherwise read
/// only on first use, long after a deployment looks healthy.
/// </summary>
public static class RequiredConfiguration
{
    private const int MinKeyBytes = 32;

    private static readonly (string Key, string Expected, Func<string, bool> IsValid)[] Rules =
    [
        ("ConnectionStrings:Default", "a PostgreSQL connection string with a Host", IsPostgres),
        ("Redis:ConnectionString", "a Redis configuration string", IsRedis),
        ("RabbitMq:Host", "an amqp URI", IsAmqpUri),
        ("ApiKeyHashing:Pepper", "Base64 of at least 32 bytes", IsKey),
        ("Jwt:SigningKey", "Base64 of at least 32 bytes", IsKey),
    ];

    /// <summary>Reports every bad key at once. Values are secrets and never appear.</summary>
    public static void Validate(IConfiguration configuration)
    {
        var problems = Rules
            .Where(rule => configuration[rule.Key] is not { } value
                           || string.IsNullOrWhiteSpace(value)
                           || !rule.IsValid(value))
            .Select(rule => $"\"{rule.Key}\" (expected {rule.Expected})")
            .ToList();

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "Missing or invalid configuration: " + string.Join(", ", problems) + ".");
        }
    }

    // 解析例外的訊息可能帶原值，一律吞掉只回 false。
    private static bool IsPostgres(string value)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(new NpgsqlConnectionStringBuilder(value).Host);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return false;
        }
    }

    private static bool IsRedis(string value)
    {
        try
        {
            return ConfigurationOptions.Parse(value).EndPoints.Count > 0;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return false;
        }
    }

    private static bool IsAmqpUri(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && uri.Scheme is "amqp" or "amqps" or "rabbitmq" or "rabbitmqs"
           && uri.Host.Length > 0;

    private static bool IsKey(string value)
        => Convert.TryFromBase64String(value, new byte[value.Length], out var length) && length >= MinKeyBytes;
}
