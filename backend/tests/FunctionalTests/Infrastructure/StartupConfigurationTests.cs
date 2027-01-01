using ApiKeyManagement.Infrastructure;
using ApiKeyManagement.Infrastructure.Notifications;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>A misconfigured deployment stops at startup, naming the key and never its value.</summary>
public class StartupConfigurationTests
{
    private const string Key32 = "c3RhcnR1cC10ZXN0LWtleS1ub3QtYS1yZWFsLW9uZSE=";

    // appsettings.Development.json 內公開的兩把值。
    private const string PublishedPepper = "ZGV2ZWxvcG1lbnQtb25seS1wZXBwZXItMzJieXRlcyE=";
    private const string PublishedSigningKey = "TzFKmqZI5kbLcO/Cb+m/dWAYo2Ep8PxebhpxBuwrnto=";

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
    [InlineData("Notifications:WebhookUrl", "secret-host/hook")]
    [InlineData("Notifications:WebhookUrl", "/secret/hook")]
    [InlineData("Notifications:WebhookUrl", "ftp://secret/hook")]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT", "secret-collector:4317")]
    public void MissingOrUnusableValue_NamesTheKeyOnly(string key, string? value)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        var message = validate.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain(key);
        message.Should().NotContain("secret").And.NotContain("c2VjcmV0");
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://localhost/hook")]
    [InlineData("https://hooks.example.test/x?token=1")]
    public void OptionalWebhook_IsAcceptedWhenBlankOrHttp(string url)
    {
        var values = new Dictionary<string, string?>(Valid) { ["Notifications:WebhookUrl"] = url };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().NotThrow();
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("0")]
    public void UnusableRateLimitSwitch_IsRejected(string value)
    {
        var values = new Dictionary<string, string?>(Valid) { ["ManagementRateLimit:Enabled"] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("\"ManagementRateLimit:Enabled\"");
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("true", false, false)]
    [InlineData("False", false, true)]
    [InlineData("false", true, false)]
    public void TurningTheRateLimitOff_IsWarnedAboutOutsideDevelopment(string? value, bool development, bool warned)
    {
        var values = new Dictionary<string, string?>(Valid) { ["ManagementRateLimit:Enabled"] = value };

        var warnings = RequiredConfiguration.Warnings(Build(values), development);

        warnings.Any(w => w.Contains("ManagementRateLimit:Enabled", StringComparison.Ordinal)).Should().Be(warned);
    }

    /// <summary>Bound as an empty list or as an entry nothing matches, each of these would go unnoticed.</summary>
    [Theory]
    [InlineData("SignatureValidation:AllowedAuthorities", "api.example.com")]
    [InlineData("SignatureValidation:AllowedAuthorities:0", "")]
    [InlineData("SignatureValidation:AllowedAuthorities:0", "https://api.example.com")]
    [InlineData("SignatureValidation:AllowedAuthorities:0", "api.example.com/")]
    [InlineData("SignatureValidation:AllowedAuthorities:0", "*.example.com")]
    [InlineData("SignatureValidation:AllowedAuthorities:0", "a.example.com,b.example.com")]
    public void AnUnusableAllowedAuthority_IsRejected(string key, string value)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("\"SignatureValidation:AllowedAuthorities");
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(null, true, false)]
    [InlineData("API.example.com:443", false, false)]
    [InlineData("api.example.com:8443", false, false)]
    public void AcceptingAnyAuthority_IsWarnedAboutOutsideDevelopment(string? value, bool development, bool warned)
    {
        var values = new Dictionary<string, string?>(Valid);
        if (value is not null)
            values["SignatureValidation:AllowedAuthorities:0"] = value;

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().NotThrow();
        RequiredConfiguration.Warnings(Build(values), development)
            .Any(w => w.Contains("SignatureValidation:AllowedAuthorities", StringComparison.Ordinal))
            .Should().Be(warned);
    }

    [Theory]
    [InlineData("Database:MaxPoolSize", "19")]
    [InlineData("Database:MaxPoolSize", "many")]
    [InlineData("ValidationLoad:MaxConcurrentRequests", "-1")]
    public void LimitThatIsTooLowOrNotANumber_IsRejected(string key, string value)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(key);
    }

    [Theory]
    [InlineData("Host=db", null, 30)]
    [InlineData("Host=db", "80", 80)]
    [InlineData("Host=db;Maximum Pool Size=10", null, 10)]
    [InlineData("Host=db;Maximum Pool Size=50", "20", 20)]
    public void ConnectionPool_TakesTheLowerLimit(string connectionString, string? configured, int expected)
    {
        var configuration = Build(new Dictionary<string, string?> { [InfrastructureModule.MaxPoolSizeKey] = configured });

        var effective = InfrastructureModule.WithConnectionDefaults(connectionString, configuration);

        new NpgsqlConnectionStringBuilder(effective).MaxPoolSize.Should().Be(expected);
    }

    [Fact]
    public void ConnectionOptions_OfTheOperatorComeLastAndWin()
    {
        var effective = InfrastructureModule.WithConnectionDefaults(
            "Host=db;Options=-c tcp_keepalives_idle=60", Build(new Dictionary<string, string?>()));

        new NpgsqlConnectionStringBuilder(effective).Options.Should()
            .StartWith("-c tcp_keepalives_idle=15").And.EndWith("-c tcp_keepalives_idle=60");
    }

    [Theory]
    [InlineData("ScopeRegistry:Scopes:1", "   ")]
    [InlineData("ScopeRegistry:Scopes:1", null)]
    [InlineData("ScopeRegistry:Scopes", "orders:read")]
    public void UnusableScope_NamesItsIndex(string key, string? value)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain($"\"{key}\"");
    }

    [Fact]
    public void ScopeNames_AreLimitedTo200CharactersAfterTrimming()
    {
        var atLimit = new Dictionary<string, string?>(Valid)
        {
            ["ScopeRegistry:Scopes:0"] = " " + new string('a', 200) + " ",
        };
        var overLimit = new Dictionary<string, string?>(Valid)
        {
            ["ScopeRegistry:Scopes:0"] = new string('a', 201),
        };

        var accept = () => RequiredConfiguration.Validate(Build(atLimit));
        var reject = () => RequiredConfiguration.Validate(Build(overLimit));

        accept.Should().NotThrow();
        reject.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("ScopeRegistry:Scopes:0");
    }

    [Theory]
    [InlineData(Key32, "https://idp.example.test/realms/x", "api", false, "mutually exclusive")]
    [InlineData(null, null, null, false, "Jwt:SigningKey")]
    [InlineData(null, "https://idp.example.test", null, false, "Jwt:Audience")]
    [InlineData(null, "idp.example.test", "api", false, "Jwt:Authority")]
    [InlineData(null, "ftp://idp.example.test", "api", true, "Jwt:Authority")]
    [InlineData(null, "http://idp.example.test", "api", false, "Jwt:Authority")]
    public void UnusableJwtSettings_AreRejected(
        string? signingKey, string? authority, string? audience, bool development, string expected)
    {
        var validate = () => RequiredConfiguration.Validate(Build(Jwt(signingKey, authority, audience)), development);

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(expected);
    }

    [Theory]
    [InlineData("https://idp.example.test/realms/x", false)]
    [InlineData("http://localhost:8081/realms/x", true)]
    public void OidcMode_IsAccepted(string authority, bool development)
    {
        var validate = () => RequiredConfiguration.Validate(Build(Jwt(null, authority, "api")), development);

        validate.Should().NotThrow();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("6")]
    [InlineData("-1")]
    [InlineData("two")]
    [InlineData("1.5")]
    public void UnusableForwardLimit_IsRejected(string value)
    {
        var values = new Dictionary<string, string?>(Valid) { ["ForwardedHeaders:ForwardLimit"] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("\"ForwardedHeaders:ForwardLimit\"");
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("1", 1)]
    [InlineData("5", 5)]
    public void ForwardLimit_DefaultsToOne(string? value, int expected)
    {
        var values = new Dictionary<string, string?>(Valid) { ["ForwardedHeaders:ForwardLimit"] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().NotThrow();
        RequiredConfiguration.ForwardLimit(Build(values)).Should().Be(expected);
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("0")]
    public void AnUnusableLegacyRoleSwitch_IsRejected(string value)
    {
        var values = new Dictionary<string, string?>(Valid) { ["Jwt:AcceptLegacySystemRole"] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("\"Jwt:AcceptLegacySystemRole\"");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("FALSE", false)]
    public void TheLegacyRole_IsWarnedAboutWhileAcceptedOutsideDevelopment(string? value, bool warned)
    {
        var values = new Dictionary<string, string?>(Valid) { ["Jwt:AcceptLegacySystemRole"] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().NotThrow();
        RequiredConfiguration.Warnings(Build(values), isDevelopment: false)
            .Where(w => w.Contains("Jwt:AcceptLegacySystemRole", StringComparison.Ordinal))
            .Should().HaveCount(warned ? 1 : 0);
        RequiredConfiguration.Warnings(Build(values), isDevelopment: true).Should().BeEmpty();
    }

    [Fact]
    public void AnAudience_IsOptionalWithASigningKey()
    {
        var validate = () => RequiredConfiguration.Validate(Build(Jwt(Key32, null, "api")));

        validate.Should().NotThrow();
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("1")]
    public void AnUnusableTokenTypeSwitch_IsRejected(string value)
    {
        var values = new Dictionary<string, string?>(Valid) { ["Jwt:RequireAccessTokenType"] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("\"Jwt:RequireAccessTokenType\"");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("false", false)]
    [InlineData("TRUE", true)]
    public void TheTokenType_IsRequiredOnlyWhenAsked(string? value, bool required)
    {
        var values = new Dictionary<string, string?>(Valid) { ["Jwt:RequireAccessTokenType"] = value };

        RequiredConfiguration.RequiresAccessTokenType(Build(values)).Should().Be(required);
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(null, true, false)]
    [InlineData("https://idp.example.test", false, false)]
    public void TheSymmetricMode_IsWarnedAboutOutsideDevelopment(string? authority, bool development, bool warned)
    {
        var values = authority is null ? Valid : Jwt(null, authority, "api");

        var warnings = RequiredConfiguration.Warnings(Build(values), development);

        warnings.Where(w => w.StartsWith("\"Jwt:SigningKey\"", StringComparison.Ordinal))
            .Should().HaveCount(warned ? 1 : 0);
    }

    [Theory]
    [InlineData("secret!!")]
    [InlineData("c2VjcmV0")]
    [InlineData(Key32)]
    [InlineData(PublishedPepper)]
    public void AnUnusablePreviousPepper_StopsTheStart(string previous)
    {
        var values = new Dictionary<string, string?>(Valid) { ["ApiKeyHashing:PreviousPepper"] = previous };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        var message = validate.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain("ApiKeyHashing:PreviousPepper").And.NotContain(previous);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("cHJldmlvdXMtdGVzdC1rZXktbm90LWEtcmVhbC1vbmU=", true)]
    public void APreviousPepper_IsAcceptedAndRemindsUntilItIsRemoved(string? previous, bool warned)
    {
        var values = new Dictionary<string, string?>(Valid) { ["ApiKeyHashing:PreviousPepper"] = previous };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().NotThrow();
        foreach (var development in new[] { true, false })
        {
            RequiredConfiguration.Warnings(Build(values), development)
                .Count(w => w.StartsWith("\"ApiKeyHashing:PreviousPepper\"", StringComparison.Ordinal))
                .Should().Be(warned ? 1 : 0);
        }
    }

    /// <summary>Kestrel's own precedence: configured endpoints, then urls, then the port lists.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(true, "urls=http://+:8080")]
    [InlineData(true, "http_ports=8080")]
    [InlineData(true, "Kestrel:Endpoints:Api:Url=http://+:8080", "urls=https://+:8443")]
    [InlineData(true, "urls=http://+:8080", "Security:InternalTrafficEncrypted=false")]
    [InlineData(false, "urls=http://+:8080", "Security:InternalTrafficEncrypted=true")]
    [InlineData(false, "urls=https://+:8443")]
    [InlineData(false, "urls=http://+:8080;HTTPS://+:8443")]
    [InlineData(false, "https_ports=8443", "http_ports=")]
    [InlineData(false, "Kestrel:Endpoints:Https:Url=https://+:8080", "http_ports=8080")]
    public void ListeningOnPlainHttpOnly_IsWarnedAboutOutsideDevelopment(bool warned, params string[] settings)
    {
        var values = new Dictionary<string, string?>(Valid);
        foreach (var setting in settings)
            values[setting.Split('=', 2)[0]] = setting.Split('=', 2)[1];

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().NotThrow();
        RequiredConfiguration.Warnings(Build(values), isDevelopment: false)
            .Count(w => w.Contains("Security:InternalTrafficEncrypted", StringComparison.Ordinal))
            .Should().Be(warned ? 1 : 0);
        RequiredConfiguration.Warnings(Build(values), isDevelopment: true).Should().BeEmpty();
    }

    [Fact]
    public void AnUnusableInternalTrafficSwitch_IsRejected()
    {
        var values = new Dictionary<string, string?>(Valid) { ["Security:InternalTrafficEncrypted"] = "mesh" };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().WithMessage("*\"Security:InternalTrafficEncrypted\"*");
    }

    [Theory]
    [InlineData("http://hooks.internal/services/secret", false, true)]
    [InlineData("HTTP://hooks.example.test/secret", false, true)]
    [InlineData("https://hooks.example.test/secret", false, false)]
    [InlineData("http://localhost/secret", true, false)]
    [InlineData(null, false, false)]
    public void APlainHttpWebhook_IsWarnedAboutOutsideDevelopment(string? url, bool development, bool warned)
    {
        var values = new Dictionary<string, string?>(Valid) { ["Notifications:WebhookUrl"] = url };

        var warnings = RequiredConfiguration.Warnings(Build(values), development)
            .Where(w => w.Contains("Notifications:WebhookUrl", StringComparison.Ordinal)).ToList();

        warnings.Should().HaveCount(warned ? 1 : 0);
        warnings.Should().NotContain(w => w.Contains("secret", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Jwt:AgentClients", "ai-assistant", "Jwt:HumanClients:0", "admin-console", "expected a list")]
    [InlineData("Jwt:HumanClients", "admin-console", "Jwt:AgentClients:0", "ai-assistant", "expected a list")]
    [InlineData("Jwt:AgentClients:0", "ai-assistant", null, null, "required with")]
    [InlineData("Jwt:AgentClients:0", "ai-assistant", "Jwt:HumanClients:0", "ai-assistant", "only one of them")]
    [InlineData("Jwt:AgentClients:0", "", "Jwt:HumanClients:0", "admin-console", "Jwt:AgentClients:0")]
    [InlineData("Jwt:AgentClients:0", "ai-assistant ", "Jwt:HumanClients:0", "admin-console", "Jwt:AgentClients:0")]
    // 清單鍵存在但是純量：空字串也不能當成沒有設定。
    [InlineData("Jwt:AgentClients", "", null, null, "Jwt:AgentClients")]
    [InlineData("Jwt:AgentClients", "", "Jwt:HumanClients:0", "admin-console", "expected a list")]
    [InlineData("Jwt:HumanClients", "", null, null, "expected a list")]
    [InlineData("Jwt:HumanClients", "  ", null, null, "expected a list")]
    public void UnusableClientLists_AreRejected(
        string key, string value, string? otherKey, string? otherValue, string reason)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };
        if (otherKey is not null)
            values[otherKey] = otherValue;

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(reason);
    }

    [Theory]
    [InlineData("Jwt:HumanClients:0", "admin-console", null, null)]
    [InlineData("Jwt:AgentClients:0", "ai-assistant", "Jwt:HumanClients:0", "admin-console")]
    [InlineData("Jwt:AgentClients:0", "ai-assistant", "Jwt:HumanClients:0", "AI-Assistant")]
    public void UsableClientLists_Pass(string key, string value, string? otherKey, string? otherValue)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };
        if (otherKey is not null)
            values[otherKey] = otherValue;

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().NotThrow();
    }

    [Theory]
    [InlineData("ManagementRateLimit:AgentRequestsPerMinute", "0", false)]
    [InlineData("ManagementRateLimit:AgentRequestsPerMinute", "many", false)]
    [InlineData("ManagementRateLimit:AgentRequestsPerMinute", "10001", false)]
    [InlineData("ManagementRateLimit:AgentRequestsPerMinute", "1", true)]
    [InlineData("ManagementRateLimit:AgentHeavyOperationsPerMinute", "-1", false)]
    [InlineData("ManagementRateLimit:AgentHeavyOperationsPerMinute", "1001", false)]
    [InlineData("ManagementRateLimit:AgentHeavyOperationsPerMinute", "1000", true)]
    public void AgentAllowances_MustBeUsableNumbers(string key, string value, bool usable)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        if (usable)
            validate.Should().NotThrow();
        else
            validate.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(key);
    }

    // .NET 讀 JSON 的空陣列得到空字串，和環境變數的 "" 分不出來，一樣拒絕；沒有任何 AI 就整個鍵不寫。
    [Fact]
    public void AnEmptyAgentArray_IsRefusedLikeAnEmptyString()
    {
        using var json = new MemoryStream("""{"Jwt":{"AgentClients":[],"HumanClients":["admin-console"]}}"""u8.ToArray());
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(Valid).AddJsonStream(json).Build();

        var validate = () => RequiredConfiguration.Validate(configuration);

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("Jwt:AgentClients");
    }

    private static Dictionary<string, string?> Jwt(string? signingKey, string? authority, string? audience)
        => new(Valid)
        {
            ["Jwt:SigningKey"] = signingKey,
            ["Jwt:Authority"] = authority,
            ["Jwt:Audience"] = audience,
        };

    [Theory]
    [InlineData("Jwt:SigningKey", PublishedSigningKey)]
    [InlineData("ApiKeyHashing:Pepper", PublishedPepper)]
    public void APublishedDevelopmentSecret_StopsAnythingButDevelopment(string key, string published)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = published };

        var deployed = () => RequiredConfiguration.Validate(Build(values));
        var development = () => RequiredConfiguration.Validate(Build(values), isDevelopment: true);

        var message = deployed.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain(key).And.NotContain(published);
        development.Should().NotThrow();
        RequiredConfiguration.Warnings(Build(values), isDevelopment: true).Should().BeEmpty();
    }

    [Fact]
    public void AllowingDevelopmentSecrets_StartsAndWarnsOnce()
    {
        var values = new Dictionary<string, string?>(Valid)
        {
            ["Jwt:SigningKey"] = PublishedSigningKey,
            ["ApiKeyHashing:Pepper"] = PublishedPepper,
            ["Security:AllowDevelopmentSecrets"] = "true",
        };

        var validate = () => RequiredConfiguration.Validate(Build(values));

        validate.Should().NotThrow();
        var warnings = RequiredConfiguration.Warnings(Build(values), isDevelopment: false);
        var warning = warnings.Should().ContainSingle(w => w.Contains("Security:AllowDevelopmentSecrets")).Subject;
        warning.Should().Contain("Jwt:SigningKey").And.Contain("ApiKeyHashing:Pepper")
            .And.NotContain(PublishedPepper).And.NotContain(PublishedSigningKey);
    }

    [Theory]
    [InlineData("ConnectionStrings:Default", "Host=db", true)]
    [InlineData("ConnectionStrings:Default", "Host=db;SSL Mode=Disable", true)]
    [InlineData("ConnectionStrings:Default", "Host=db;SSL Mode=Prefer", true)]
    [InlineData("ConnectionStrings:Default", "Host=db;SSL Mode=Require", true)]
    [InlineData("ConnectionStrings:Default", "Host=db;SSL Mode=VerifyCA", false)]
    [InlineData("ConnectionStrings:Default", "Host=db;SSL Mode=VerifyFull", false)]
    [InlineData("Redis:ConnectionString", "redis:6379", true)]
    [InlineData("Redis:ConnectionString", "redis:6379,ssl=true", false)]
    [InlineData("RabbitMq:Host", "amqp://u:p@rabbit/", true)]
    [InlineData("RabbitMq:Host", "amqps://u:p@rabbit/", false)]
    public void AnUnencryptedConnection_IsWarnedAboutOutsideDevelopment(string key, string value, bool warned)
    {
        var values = new Dictionary<string, string?>(Valid) { [key] = value };

        var warnings = RequiredConfiguration.Warnings(Build(values), isDevelopment: false);

        warnings.Where(w => w.Contains(key)).Should().HaveCount(warned ? 1 : 0);
        warnings.Should().NotContain(w => w.Contains(value));
        RequiredConfiguration.Warnings(Build(values), isDevelopment: true).Should().BeEmpty();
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
        log.Entries.First().Message.Should().Contain("Notifications:WebhookUrl");
    }

    private static Notification Notification(string severity) => new(
        "tenant-A", "subject", "message", new Dictionary<string, string> { ["severity"] = severity });

    private static IConfiguration Build(IEnumerable<KeyValuePair<string, string?>> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
