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
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ApiKeyManagement.Infrastructure;

public static class InfrastructureModule
{
    public const string MaxPoolSizeKey = "Database:MaxPoolSize";
    public const string MaxAutoPrepareKey = "Database:MaxAutoPrepare";

    // 驅動程式預設 100，恰為 PostgreSQL max_connections 的預設值：一個忙碌的實例就能擋掉其他所有連線。
    private const int DefaultMaxPoolSize = 30;

    private const int DefaultMaxAutoPrepare = 20;

    // 行程或節點當機時沒有人關閉連線，伺服器預設約兩小時後才發現；期間連線名額與持有的鎖都不釋放，
    // 其他副本的背景工作會停住。約 30 秒內偵測。keepalive 只管閒置的連線；當機瞬間伺服器正在回傳資料時走的是重傳，
    // 沒有 tcp_user_timeout 要約 16 分鐘。它也會切斷超過這段時間不收資料的用戶端，所以查詢結果不能邊等外部邊讀。
    private const string DeadPeerDetection =
        "-c tcp_keepalives_idle=15 -c tcp_keepalives_interval=5 -c tcp_keepalives_count=3 -c tcp_user_timeout=30000";

    private const int MaxRowsPerCommand = 50;

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is required.");

        services.AddDbContextPool<AppDbContext>(options =>
            options.UseNpgsql(
                    WithConnectionDefaults(connectionString, configuration),
                    // 一次存檔的敘述會組成一個字串；筆數不設限時會長到進入 LOH（ADR-038 §6）。
                    npgsql => npgsql.MaxBatchSize(MaxRowsPerCommand))
                // 例外會往上拋並在邊界記錄一次；EF 自己再各記一份完整堆疊，資料庫停機時日誌會多出數倍。
                .ConfigureWarnings(warnings => warnings.Log(
                    (CoreEventId.QueryIterationFailed, LogLevel.Debug),
                    (CoreEventId.SaveChangesFailed, LogLevel.Debug),
                    (RelationalEventId.ConnectionError, LogLevel.Debug))));

        // ADR-032 §1: singleton so the pooled DbContext can resolve it while harvesting.
        services.AddHttpContextAccessor();
        services.AddSingleton<IEventMetadataAccessor, HttpEventMetadataAccessor>();

        // Register ITenantQueryContext (AppDbContext implements it)
        services.AddScoped<ITenantQueryContext>(sp => sp.GetRequiredService<AppDbContext>());

        // Repositories
        services.AddScoped<IApiKeyRepository, ApiKeyRepository>();
        services.AddScoped<IApiKeyReadRepository, ApiKeyRepository>();
        services.AddScoped<IKeyValidationReader, KeyValidationReader>();
        services.AddScoped<IKeyNoticeRepository, KeyNoticeRepository>();
        services.AddScoped<IAccessPolicyRepository, AccessPolicyRepository>();
        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddScoped<ITenantReadRepository, TenantRepository>();
        services.AddScoped<IConsumerRepository, ConsumerRepository>();
        services.AddScoped<IConsumerReadRepository, ConsumerRepository>();
        services.AddScoped<IScopeRegistry, ScopeRegistryRepository>();
        services.AddScoped<IPlatformSettingsRepository, PlatformSettingsRepository>();
        services.AddScoped<IPlatformSettingsReader, PlatformSettingsRepository>();
        services.AddScoped<RevokedTokenStore>();
        services.AddScoped<IRevokedTokens>(sp => sp.GetRequiredService<RevokedTokenStore>());
        services.AddScoped<IUserSignOutRepository, UserSignOutRepository>();
        services.AddScoped<SignatureNonceStore>();
        services.AddScoped<ISignatureNonceStore>(sp => sp.GetRequiredService<SignatureNonceStore>());
        services.AddScoped<ITeamRepository, TeamRepository>();
        services.AddScoped<IAccessGrantRepository, AccessGrantRepository>();
        services.AddScoped<IAuditEntryRepository, AuditEntryRepository>();
        services.AddScoped<IAuditRetentionImpact, AuditEntryRepository>();
        services.AddScoped<IAuditExportJobRepository, AuditExportJobRepository>();
        services.AddScoped<ISecurityEventRepository, SecurityEventRepository>();
        services.AddMetrics();
        services.AddSingleton<SecurityEventChannel>();
        services.AddSingleton<ISecurityEventRecorder>(sp => sp.GetRequiredService<SecurityEventChannel>());
        services.AddSingleton<SecurityEventGroupLimit>();
        services.AddSingleton<LegacySystemRole>();
        services.AddScoped<SecurityEventWriter>();
        services.AddScoped<IDetectionRuleRepository, DetectionRuleRepository>();
        services.AddScoped<IDetectionRuleReadRepository, DetectionRuleRepository>();
        services.AddScoped<ISecurityAlertRepository, SecurityAlertRepository>();
        services.AddScoped<ISecurityAlertReadRepository, SecurityAlertRepository>();
        services.AddScoped<ISecurityAlertSettingsRepository, SecurityAlertSettingsRepository>();
        services.AddScoped<ISecurityEventAlertRepository, SecurityEventAlertRepository>();
        services.AddScoped<ISecurityEventAlertReadRepository, SecurityEventAlertRepository>();
        services.AddScoped<ISecurityEventStatistics, SecurityEventStatistics>();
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

    /// <summary>
    /// Bounds the pool (a lower limit in the connection string itself still wins), lets the server plan
    /// recurring statements once per connection instead of once per call, and has it notice a dead peer.
    /// </summary>
    public static string WithConnectionDefaults(string connectionString, IConfiguration configuration)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        builder.MaxPoolSize = Math.Min(
            builder.MaxPoolSize, configuration.GetValue<int?>(MaxPoolSizeKey) ?? DefaultMaxPoolSize);
        builder.MaxAutoPrepare = configuration.GetValue<int?>(MaxAutoPrepareKey) ?? DefaultMaxAutoPrepare;
        // 沒有任何程式改動 session 層級的狀態（鎖都是交易級，scripts/source-lint.sh 檢查），歸還連線時不必重置。
        // 有已備妥的敘述時，驅動程式的重置是一串個別指令，每個請求都要付一次。
        if (builder.MaxAutoPrepare > 0)
            builder.NoResetOnClose = true;
        // 連線字串自己的值寫在後面，優先採用。
        builder.Options = $"{DeadPeerDetection} {builder.Options}".TrimEnd();

        return builder.ConnectionString;
    }
}
