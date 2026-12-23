using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Infrastructure.Events;
using ApiKeyManagement.Infrastructure.GeoIp;
using ApiKeyManagement.Infrastructure.Notifications;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Persistence.Repositories;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.Infrastructure.Telemetry;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.Monitoring;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ApiKeyManagement.Infrastructure;

public static class InfrastructureModule
{
    public const string MaxPoolSizeKey = "Database:MaxPoolSize";

    // 驅動程式預設 100，恰為 PostgreSQL max_connections 的預設值：一個忙碌的實例就能擋掉其他所有連線。
    private const int DefaultMaxPoolSize = 30;

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is required.");

        services.AddDbContextPool<AppDbContext>(options =>
            options.UseNpgsql(WithPoolLimit(connectionString, configuration)));

        // ADR-032 §1: singleton so the pooled DbContext can resolve it while harvesting.
        services.AddHttpContextAccessor();
        services.AddSingleton<IEventMetadataAccessor, HttpEventMetadataAccessor>();

        // Register ITenantQueryContext (AppDbContext implements it)
        services.AddScoped<ITenantQueryContext>(sp => sp.GetRequiredService<AppDbContext>());

        // Repositories
        services.AddScoped<IApiKeyRepository, ApiKeyRepository>();
        services.AddScoped<IApiKeyReadRepository, ApiKeyRepository>();
        services.AddScoped<IKeyValidationReader, KeyValidationReader>();
        services.AddScoped<IAccessPolicyRepository, AccessPolicyRepository>();
        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddScoped<ITenantReadRepository, TenantRepository>();
        services.AddScoped<IConsumerRepository, ConsumerRepository>();
        services.AddScoped<IConsumerReadRepository, ConsumerRepository>();
        services.AddScoped<IScopeRegistry, ScopeRegistryRepository>();
        services.AddScoped<SignatureNonceStore>();
        services.AddScoped<ISignatureNonceStore>(sp => sp.GetRequiredService<SignatureNonceStore>());
        services.AddScoped<ITeamRepository, TeamRepository>();
        services.AddScoped<IAccessGrantRepository, AccessGrantRepository>();
        services.AddScoped<IAuditEntryRepository, AuditEntryRepository>();
        services.AddScoped<IAuditExportJobRepository, AuditExportJobRepository>();
        services.AddScoped<IDetectionRuleRepository, DetectionRuleRepository>();
        services.AddScoped<IDetectionRuleReadRepository, DetectionRuleRepository>();
        services.AddScoped<ISecurityAlertRepository, SecurityAlertRepository>();
        services.AddScoped<ISecurityAlertReadRepository, SecurityAlertRepository>();
        services.AddScoped<IUsageBaselineRepository, UsageBaselineRepository>();
        services.AddScoped<ILockRequestDeadLetterRepository, LockRequestDeadLetterRepository>();
        services.AddOptions<DetectionOptions>().Bind(configuration.GetSection(DetectionOptions.SectionName));
        services.AddOptions<ScopeRegistryOptions>().Bind(configuration.GetSection(ScopeRegistryOptions.SectionName));
        services.AddScoped<ScopeRegistrySync>();
        services.AddOptions<SignatureValidationOptions>()
            .Bind(configuration.GetSection(SignatureValidationOptions.SectionName));
        services.AddNotifications(configuration);
        services.AddOptions<GeoIpOptions>().Bind(configuration.GetSection(GeoIpOptions.SectionName));
        services.AddSingleton<IGeoIpResolver, ConfiguredGeoIpResolver>();
        services.AddValidationTelemetry(configuration);

        // ADR-017: HMAC-SHA256 + pepper key hasher; options validation runs at first resolution (fail-fast).
        services.AddOptions<ApiKeyHashingOptions>().Bind(configuration.GetSection(ApiKeyHashingOptions.SectionName));
        services.AddSingleton<IApiKeyHasher, HmacApiKeyHasher>();

        // Clock injection for deterministic expiry-boundary tests.
        services.AddSingleton(TimeProvider.System);

        return services;
    }

    /// <summary>A lower limit in the connection string itself still wins.</summary>
    public static string WithPoolLimit(string connectionString, IConfiguration configuration)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        builder.MaxPoolSize = Math.Min(
            builder.MaxPoolSize, configuration.GetValue<int?>(MaxPoolSizeKey) ?? DefaultMaxPoolSize);

        return builder.ConnectionString;
    }
}
