using System.Diagnostics.Metrics;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace ApiKeyManagement.Infrastructure.Observability;

/// <summary>
/// Pushes metrics over OTLP when an endpoint is configured; without one nothing listens to the meters.
/// The remaining settings are the standard OTEL_* variables, read by the SDK itself.
/// </summary>
public static class MetricsModule
{
    public const string EndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    private const string ServiceName = "apikeymgmt-api";
    private const string NpgsqlMeter = "Npgsql";

    private static readonly string[] Meters =
    [
        "ApiKeyManagement.*",
        "Microsoft.AspNetCore.Hosting",
        "System.Runtime",
        NpgsqlMeter,
    ];

    public static IServiceCollection AddMetricsExport(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration[EndpointKey]))
            return services;

        services.AddOpenTelemetry()
            // 環境變數 OTEL_SERVICE_NAME 後加，優先於這裡的預設名稱。
            .ConfigureResource(resource => resource.AddService(ServiceName).AddEnvironmentVariableDetector())
            .WithMetrics(metrics => metrics
                .AddMeter(Meters)
                .AddView(WithoutConnectionString)
                // 這些物件平常到第一次使用才建立；提早建立，計數器才會從 0 開始送出。
                .AddInstrumentation(sp => sp.GetRequiredService<ISecurityEventRecorder>())
                .AddInstrumentation(sp => sp.GetRequiredService<INotificationSender>())
                .AddInstrumentation(sp => sp.GetRequiredService<IValidationTelemetry>())
                .AddInstrumentation(sp => sp.GetRequiredService<LegacySystemRole>())
                .AddInstrumentation(sp => sp.GetRequiredService<OutboxStatistics>())
                .AddOtlpExporter());

        return services;
    }

    // 驅動程式以連線字串（去掉密碼）當連線池名稱；主機與帳號不該送進監控系統，只留列出的標籤。
    private static MetricStreamConfiguration? WithoutConnectionString(Instrument instrument)
        => instrument.Meter.Name == NpgsqlMeter
            ? new MetricStreamConfiguration { TagKeys = ["db.client.connection.state", "error.type"] }
            : null;
}
