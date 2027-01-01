using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using ApiKeyManagement.Infrastructure.Observability;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Signatures;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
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

    public const string AllowDevelopmentSecretsKey = "Security:AllowDevelopmentSecrets";

    private const string PreviousPepperKey = "ApiKeyHashing:PreviousPepper";

    // appsettings.Development.json 公開在版本庫裡的值（解碼後的 SHA-256）。
    private static readonly (string Key, string Digest)[] PublishedSecrets =
    [
        ("Jwt:SigningKey", "A68F0B6825382ADCF69198BA3872D065EFC0BF27BE905CA748A00BAF47462A6F"),
        ("ApiKeyHashing:Pepper", "2D466CA336E6E5249E0BBAE77BCECF1B1FB8A1697054110273844D0172AD60E8"),
        (PreviousPepperKey, "2D466CA336E6E5249E0BBAE77BCECF1B1FB8A1697054110273844D0172AD60E8"),
    ];

    private const string LegacySystemRoleKey = "Jwt:AcceptLegacySystemRole";

    private const string ManagementRateLimitKey = "ManagementRateLimit:Enabled";

    private const string AccessTokenTypeKey = "Jwt:RequireAccessTokenType";

    private const string AgentClientsKey = "Jwt:AgentClients";
    private const string HumanClientsKey = "Jwt:HumanClients";
    private const int MaxClientIdLength = 200;

    private const string AgentRequestsKey = "ManagementRateLimit:AgentRequestsPerMinute";
    private const string AgentHeavyOperationsKey = "ManagementRateLimit:AgentHeavyOperationsPerMinute";

    private const string InternalTrafficEncryptedKey = "Security:InternalTrafficEncrypted";

    // 選填的開關。
    private static readonly string[] Switches =
        [LegacySystemRoleKey, ManagementRateLimitKey, AccessTokenTypeKey, InternalTrafficEncryptedKey];

    private const string KnownNetworksKey = "ForwardedHeaders:KnownNetworks";

    private const string AllowedAuthoritiesKey =
        $"{SignatureValidationOptions.SectionName}:{nameof(SignatureValidationOptions.AllowedAuthorities)}";

    private const string ForwardLimitKey = "ForwardedHeaders:ForwardLimit";
    private const int MaxForwardLimit = 5;

    private static readonly (string Key, string Expected, Func<string, bool> IsValid)[] Rules =
    [
        ("ConnectionStrings:Default", "a PostgreSQL connection string with a Host", IsPostgres),
        ("Redis:ConnectionString", "a Redis configuration string", IsRedis),
        ("RabbitMq:Host", "an amqp URI", IsAmqpUri),
        ("ApiKeyHashing:Pepper", "Base64 of at least 32 bytes", IsKey),
    ];

    /// <summary>Reports every bad key at once. Values are secrets and never appear.</summary>
    public static void Validate(IConfiguration configuration, bool isDevelopment = false)
    {
        var problems = Rules
            .Where(rule => configuration[rule.Key] is not { } value
                           || string.IsNullOrWhiteSpace(value)
                           || !rule.IsValid(value))
            .Select(rule => $"\"{rule.Key}\" (expected {rule.Expected})")
            .Concat(JwtProblems(configuration, isDevelopment))
            .Concat(ClientProblems(configuration))
            .Concat(AgentRateProblems(configuration))
            .Concat(SwitchProblems(configuration))
            .Concat(UrlProblems(configuration))
            .Concat(ScopeProblems(configuration))
            .Concat(KnownNetworkProblems(configuration))
            .Concat(ForwardLimitProblems(configuration))
            .Concat(AllowedAuthorityProblems(configuration))
            .Concat(PositiveNumberProblems(configuration))
            .Concat(PreviousPepperProblems(configuration))
            .Concat(PublishedSecretProblems(configuration, isDevelopment))
            .ToList();

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "Missing or invalid configuration: " + string.Join(", ", problems) + ".");
        }
    }

    /// <summary>What a non-development deployment should know about itself; keys only, never values.</summary>
    public static IReadOnlyList<string> Warnings(IConfiguration configuration, bool isDevelopment)
    {
        var warnings = new List<string>();

        // 開發環境也提醒：換完忘了移除，舊 pepper 就一直有效。
        if (!string.IsNullOrWhiteSpace(configuration[PreviousPepperKey]))
        {
            warnings.Add($"\"{PreviousPepperKey}\" is set: keys hashed with it are still accepted; remove it once "
                         + "GET /api/v1/admin/pepper-usage reports no key left on it");
        }

        if (isDevelopment)
            return warnings;

        var published = PublishedSecretsIn(configuration).ToList();
        if (published.Count > 0)
        {
            warnings.Add(
                $"\"{AllowDevelopmentSecretsKey}\" is set: the published development value of "
                + string.Join(", ", published.Select(key => $"\"{key}\"")) + " is accepted");
        }

        if (AcceptsLegacySystemRole(configuration))
        {
            warnings.Add($"\"{LegacySystemRoleKey}\" is true: tokens with the System role, "
                         + "which may call every internal endpoint, are still accepted");
        }

        // 能驗章的人也能簽出任何身分；正式環境應改接 IdP。
        if (string.IsNullOrWhiteSpace(configuration["Jwt:Authority"]))
        {
            warnings.Add("\"Jwt:SigningKey\" is in use: whoever holds it can issue a token for any role; "
                         + "set \"Jwt:Authority\" to use an identity provider");
        }

        if (!ListensOnHttps(configuration)
            && !string.Equals(configuration[InternalTrafficEncryptedKey], "true", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("the API listens on plain http only: tokens and API keys cross the network unencrypted; "
                         + $"serve https or, if a service mesh encrypts the traffic, set \"{InternalTrafficEncryptedKey}\"");
        }

        if (!ManagementRateLimitEnabled(configuration))
            warnings.Add($"\"{ManagementRateLimitKey}\" is false: the management API accepts any request rate");

        // 只用 Bearer 金鑰的部署用不到它，所以不列為必填。
        if (!configuration.GetSection(AllowedAuthoritiesKey).GetChildren().Any())
        {
            warnings.Add($"\"{AllowedAuthoritiesKey}\" is empty: signed requests are accepted for "
                         + "whatever host name the gateway reports");
        }

        if (configuration["ConnectionStrings:Default"] is { } postgres
            && new NpgsqlConnectionStringBuilder(postgres).SslMode < SslMode.VerifyCA)
        {
            warnings.Add("\"ConnectionStrings:Default\" does not require TLS to a verified server "
                         + "(SSL Mode below VerifyCA; Require encrypts but accepts any certificate)");
        }

        if (configuration["Redis:ConnectionString"] is { } redis && !ConfigurationOptions.Parse(redis).Ssl)
            warnings.Add("\"Redis:ConnectionString\" does not use TLS (ssl=true)");

        if (Uri.TryCreate(configuration["RabbitMq:Host"], UriKind.Absolute, out var broker)
            && broker.Scheme is "amqp" or "rabbitmq")
        {
            warnings.Add("\"RabbitMq:Host\" does not use TLS (amqps)");
        }

        if (Uri.TryCreate(configuration["Notifications:WebhookUrl"], UriKind.Absolute, out var webhook)
            && webhook.Scheme == Uri.UriSchemeHttp)
        {
            warnings.Add("\"Notifications:WebhookUrl\" does not use TLS (https): "
                         + "notifications carry user identifiers and source addresses");
        }

        return warnings;
    }

    // 依 Kestrel 的優先順序：有設定端點就只看端點，否則 urls，最後才是 HTTPS_PORTS。
    private static bool ListensOnHttps(IConfiguration configuration)
    {
        var endpoints = configuration.GetSection("Kestrel:Endpoints").GetChildren()
            .Select(endpoint => endpoint["Url"])
            .ToList();
        if (endpoints.Count > 0)
            return endpoints.Any(IsHttpsAddress);

        return configuration["urls"] is { Length: > 0 } urls
            ? urls.Split(';').Any(IsHttpsAddress)
            : !string.IsNullOrWhiteSpace(configuration["https_ports"]);
    }

    private static bool IsHttpsAddress(string? address)
        => address?.TrimStart().StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true;

    private static IEnumerable<string> PublishedSecretProblems(IConfiguration configuration, bool isDevelopment)
        => isDevelopment || string.Equals(
            configuration[AllowDevelopmentSecretsKey], "true", StringComparison.OrdinalIgnoreCase)
            ? []
            : PublishedSecretsIn(configuration)
                .Select(key => $"\"{key}\" (the published development value; generate your own)");

    private static IEnumerable<string> PublishedSecretsIn(IConfiguration configuration)
        => PublishedSecrets
            .Where(secret => configuration[secret.Key] is { } value && IsKey(value)
                && Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(value))) == secret.Digest)
            .Select(secret => secret.Key);

    // 選填。和目前的相同代表換錯了值：舊金鑰會立刻全部失效。
    private static IEnumerable<string> PreviousPepperProblems(IConfiguration configuration)
    {
        if (configuration[PreviousPepperKey] is not { } previous || string.IsNullOrWhiteSpace(previous))
            yield break;

        if (!IsKey(previous))
        {
            yield return $"\"{PreviousPepperKey}\" (expected Base64 of at least 32 bytes)";
        }
        else if (configuration["ApiKeyHashing:Pepper"] is { } current && IsKey(current)
                 && Convert.FromBase64String(current).AsSpan().SequenceEqual(Convert.FromBase64String(previous)))
        {
            yield return $"\"{PreviousPepperKey}\" (expected a different value from \"ApiKeyHashing:Pepper\")";
        }
    }

    // ADR-036 §1：OIDC 與對稱金鑰二擇一；並存時對稱金鑰就是繞過 IdP 的後門。
    private static IEnumerable<string> JwtProblems(IConfiguration configuration, bool isDevelopment)
    {
        var signingKey = configuration["Jwt:SigningKey"];
        var authority = configuration["Jwt:Authority"];
        var hasAudience = !string.IsNullOrWhiteSpace(configuration["Jwt:Audience"]);

        if (string.IsNullOrWhiteSpace(authority))
        {
            if (string.IsNullOrWhiteSpace(signingKey))
                yield return "\"Jwt:SigningKey\" or \"Jwt:Authority\" (expected exactly one)";
            else if (!IsKey(signingKey))
                yield return "\"Jwt:SigningKey\" (expected Base64 of at least 32 bytes)";

            yield break;
        }

        if (!string.IsNullOrWhiteSpace(signingKey))
            yield return "\"Jwt:SigningKey\" and \"Jwt:Authority\" (mutually exclusive)";

        if (!(Uri.TryCreate(authority, UriKind.Absolute, out var uri)
              && (uri.Scheme == "https" || (isDevelopment && uri.Scheme == "http"))))
        {
            yield return "\"Jwt:Authority\" (expected an https URL; http only in Development)";
        }

        if (!hasAudience)
            yield return "\"Jwt:Audience\" (required with \"Jwt:Authority\")";
    }

    // 上限與平台設定的人員額度相同；太大的值會讓補充週期變成 0。
    private static readonly (string Key, int Default, int Max)[] AgentRates =
        [(AgentRequestsKey, 60, 10_000), (AgentHeavyOperationsKey, 10, 1_000)];

    /// <summary>The per-minute allowances of an AI agent (ADR-062 §5). Call after <see cref="Validate"/>.</summary>
    public static (int Requests, int HeavyOperations) AgentRateLimits(IConfiguration configuration)
    {
        var limits = AgentRates
            .Select(rate => configuration[rate.Key] is { Length: > 0 } value
                ? int.Parse(value, CultureInfo.InvariantCulture)
                : rate.Default)
            .ToArray();

        return (limits[0], limits[1]);
    }

    private static IEnumerable<string> AgentRateProblems(IConfiguration configuration)
        => AgentRates
            .Where(rate => configuration[rate.Key] is { Length: > 0 } value
                           && !(int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                                && number >= 1 && number <= rate.Max))
            .Select(rate => $"\"{rate.Key}\" (expected 1 to {rate.Max})");

    /// <summary>OAuth clients of AI agents (ADR-062 §1); empty means no agent may call.</summary>
    public static IReadOnlyList<string> AgentClients(IConfiguration configuration)
        => Entries(configuration, AgentClientsKey);

    /// <summary>OAuth clients people use; empty means tokens are not told apart by client.</summary>
    public static IReadOnlyList<string> HumanClients(IConfiguration configuration)
        => Entries(configuration, HumanClientsKey);

    private static List<string> Entries(IConfiguration configuration, string key)
        => configuration.GetSection(key).GetChildren().Select(entry => entry.Value ?? string.Empty).ToList();

    // 清單寫錯不能默默變成「沒有啟用」：AI 會拿到本人的完整權限。
    private static IEnumerable<string> ClientProblems(IConfiguration configuration)
    {
        foreach (var key in new[] { AgentClientsKey, HumanClientsKey })
        {
            var section = configuration.GetSection(key);
            // 空字串也算寫錯：環境變數沒帶到值時，不能當成沒有設定。有項目時的空字串不算（測試主機會替上層鍵補一個）。
            if (section.Value is { } scalar && (scalar.Length > 0 || !section.GetChildren().Any()))
                yield return $"\"{key}\" (expected a list)";

            foreach (var entry in section.GetChildren())
            {
                if (entry.Value is not { Length: > 0 and <= MaxClientIdLength } value || value.Trim() != value)
                    yield return $"\"{entry.Path}\" (expected a client id of 1 to {MaxClientIdLength} characters)";
            }
        }

        var agents = AgentClients(configuration);
        if (agents.Count == 0)
            yield break;

        var humans = HumanClients(configuration);
        if (humans.Count == 0)
            yield return $"\"{HumanClientsKey}\" (required with \"{AgentClientsKey}\")";
        else if (agents.Intersect(humans, StringComparer.Ordinal).Any())
            yield return $"\"{AgentClientsKey}\" and \"{HumanClientsKey}\" (a client can be in only one of them)";
    }

    /// <summary>Whether tokens with the former System role are still accepted; unset means yes.</summary>
    public static bool AcceptsLegacySystemRole(IConfiguration configuration)
        => IsOn(configuration, LegacySystemRoleKey);

    /// <summary>Whether the management API is rate limited; unset means yes.</summary>
    public static bool ManagementRateLimitEnabled(IConfiguration configuration)
        => IsOn(configuration, ManagementRateLimitKey);

    /// <summary>Whether only tokens typed as access tokens are accepted; unset means no.</summary>
    public static bool RequiresAccessTokenType(IConfiguration configuration)
        => configuration[AccessTokenTypeKey] is { Length: > 0 } value && bool.Parse(value);

    private static bool IsOn(IConfiguration configuration, string key)
        => configuration[key] is not { Length: > 0 } value || bool.Parse(value);

    private static IEnumerable<string> SwitchProblems(IConfiguration configuration)
        => Switches
            .Where(key => configuration[key] is { Length: > 0 } value && !bool.TryParse(value, out _))
            .Select(key => $"\"{key}\" (expected true or false)");

    // 選填；設了卻不能用，要在啟動時就知道。
    private static IEnumerable<string> UrlProblems(IConfiguration configuration)
        => new[] { "Notifications:WebhookUrl", MetricsModule.EndpointKey }
            .Where(key => configuration[key] is { } value
                          && !string.IsNullOrWhiteSpace(value)
                          && !(Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
            .Select(key => $"\"{key}\" (expected an absolute http or https URL)");

    private static IEnumerable<string> ScopeProblems(IConfiguration configuration)
    {
        var section = configuration.GetSection($"{ScopeRegistryOptions.SectionName}:{nameof(ScopeRegistryOptions.Scopes)}");

        // 單一字串（例如環境變數漏寫索引）綁定時會被忽略，等於靜默沒有任何 scope。
        if (!string.IsNullOrWhiteSpace(section.Value))
            yield return $"\"{section.Path}\" (expected a list)";

        foreach (var entry in section.GetChildren())
        {
            if (entry.Value?.Trim() is not { Length: > 0 and <= ScopeRegistryOptions.MaxNameLength })
                yield return $"\"{entry.Path}\" (expected 1 to {ScopeRegistryOptions.MaxNameLength} characters)";
        }
    }

    /// <summary>How many trusted proxies stand in front of the API.</summary>
    public static int ForwardLimit(IConfiguration configuration)
        => configuration[ForwardLimitKey] is { Length: > 0 } value
            ? int.Parse(value, CultureInfo.InvariantCulture)
            : 1;

    private static IEnumerable<string> ForwardLimitProblems(IConfiguration configuration)
    {
        if (configuration[ForwardLimitKey] is { Length: > 0 } value
            && !(int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit)
                 && limit is >= 1 and <= MaxForwardLimit))
        {
            yield return $"\"{ForwardLimitKey}\" (expected 1 to {MaxForwardLimit})";
        }
    }

    // 選填。每個背景工作同時用兩條連線（鎖與工作本身），太少時它們會占滿連線池、彼此等待。
    private static IEnumerable<string> PositiveNumberProblems(IConfiguration configuration)
        => new (string Key, int Min)[]
            {
                (InfrastructureModule.MaxPoolSizeKey, 20), ("ValidationLoad:MaxConcurrentRequests", 1),
            }
            .Where(rule => configuration[rule.Key] is { Length: > 0 } value
                           && !(int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                                && number >= rule.Min))
            .Select(rule => $"\"{rule.Key}\" (expected a number of at least {rule.Min})");

    /// <summary>Networks whose X-Forwarded-For is trusted; empty means none. Call after <see cref="Validate"/>.</summary>
    public static IReadOnlyList<IPNetwork> KnownProxyNetworks(IConfiguration configuration)
        => configuration.GetSection(KnownNetworksKey).GetChildren()
            .Select(entry => IPNetwork.Parse(entry.Value!))
            .ToList();

    private static IEnumerable<string> KnownNetworkProblems(IConfiguration configuration)
    {
        var section = configuration.GetSection(KnownNetworksKey);

        // 同 ScopeRegistry：漏寫索引的單一字串會被忽略。
        if (!string.IsNullOrWhiteSpace(section.Value))
            yield return $"\"{section.Path}\" (expected a list)";

        foreach (var entry in section.GetChildren())
        {
            if (!IPNetwork.TryParse(entry.Value, out _))
                yield return $"\"{entry.Path}\" (expected a CIDR network such as 10.0.0.0/8)";
        }
    }

    private static IEnumerable<string> AllowedAuthorityProblems(IConfiguration configuration)
    {
        var section = configuration.GetSection(AllowedAuthoritiesKey);

        // 同 ScopeRegistry：漏寫索引的單一字串會被忽略，等於沒有限制。
        if (!string.IsNullOrWhiteSpace(section.Value))
            yield return $"\"{section.Path}\" (expected a list)";

        foreach (var entry in section.GetChildren())
        {
            // 萬用字元與逗號串接在語法上是合法的主機名稱，但比不中任何請求。
            if (entry.Value is not { } value
                || value.AsSpan().ContainsAny("*,;")
                || SignatureProfile.NormalizeAuthority(value) is null)
            {
                yield return $"\"{entry.Path}\" (expected one host name with an optional port, "
                             + "without a scheme, path or wildcard)";
            }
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
