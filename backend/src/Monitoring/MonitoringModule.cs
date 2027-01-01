using ApiKeyManagement.Monitoring.AcknowledgeAlert;
using ApiKeyManagement.Monitoring.AcknowledgeSecurityAlert;
using ApiKeyManagement.Monitoring.AlertSettings;
using ApiKeyManagement.Monitoring.CalculateUsageBaselines;
using ApiKeyManagement.Monitoring.CreateDetectionRule;
using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;
using ApiKeyManagement.Monitoring.ListAlerts;
using ApiKeyManagement.Monitoring.ListRules;
using ApiKeyManagement.Monitoring.ListSecurityAlerts;
using ApiKeyManagement.Monitoring.ResolveSecurityAlert;
using ApiKeyManagement.Monitoring.NotifyKeyLeak;
using ApiKeyManagement.Monitoring.TrackKeyLifecycle;
using ApiKeyManagement.Monitoring.ResolveAlert;
using ApiKeyManagement.Monitoring.RetryLockDeadLetters;
using ApiKeyManagement.Monitoring.ToggleDetectionRule;
using ApiKeyManagement.Monitoring.UpdateDetectionRule;
using ApiKeyManagement.SharedWeb;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.Monitoring;

public static class MonitoringModule
{
    // 只列本 BC 獨有的碼；共用碼由 SharedWeb 內建（ADR-031 §2）。
    private static readonly FailureStatusMap FailureStatuses = new(new Dictionary<string, FailureStatus>
    {
        [MonitoringFailureCodes.RuleNameDuplicate] = new(StatusCodes.Status409Conflict, "Rule Name Duplicate"),
    });

    public static IServiceCollection AddMonitoringModule(this IServiceCollection services)
    {
        services.AddSingleton(FailureStatuses);
        services.AddSingleton(MonitoringErrorGuide.Instance);
        services.AddScoped<ICreateDetectionRuleHandler, CreateDetectionRuleHandler>();
        services.AddScoped<IUpdateDetectionRuleHandler, UpdateDetectionRuleHandler>();
        services.AddScoped<IToggleDetectionRuleHandler, ToggleDetectionRuleHandler>();
        services.AddScoped<IAcknowledgeAlertHandler, AcknowledgeAlertHandler>();
        services.AddScoped<IResolveAlertHandler, ResolveAlertHandler>();
        services.AddScoped<IEvaluateDetectionRulesHandler, EvaluateDetectionRulesHandler>();
        services.AddScoped<IRetryLockDeadLettersHandler, RetryLockDeadLettersHandler>();
        services.AddScoped<IEvaluateSecurityAlertsHandler, EvaluateSecurityAlertsHandler>();
        services.AddScoped<ITrackKeyLifecycleHandler, TrackKeyLifecycleHandler>();
        services.AddScoped<INotifyKeyLeakHandler, NotifyKeyLeakHandler>();
        services.AddScoped<ICalculateUsageBaselinesHandler, CalculateUsageBaselinesHandler>();
        services.AddScoped<IListRulesHandler, ListRulesHandler>();
        services.AddScoped<IListAlertsHandler, ListAlertsHandler>();
        services.AddScoped<IListSecurityAlertsHandler, ListSecurityAlertsHandler>();
        services.AddScoped<IAcknowledgeSecurityAlertHandler, AcknowledgeSecurityAlertHandler>();
        services.AddScoped<IResolveSecurityAlertHandler, ResolveSecurityAlertHandler>();
        services.AddScoped<IGetAlertSettingsHandler, GetAlertSettingsHandler>();
        services.AddScoped<IUpdateAlertSettingsHandler, UpdateAlertSettingsHandler>();
        return services;
    }

    public static void AddMonitoringConsumers(this IBusRegistrationConfigurator bus)
        => bus.AddConsumer<MonitoringDomainEventConsumer>();

    public static IEndpointRouteBuilder MapMonitoringEndpoints(this IEndpointRouteBuilder app)
    {
        CreateDetectionRuleEndpoint.Map(app);
        UpdateDetectionRuleEndpoint.Map(app);
        ToggleDetectionRuleEndpoint.Map(app);
        AcknowledgeAlertEndpoint.Map(app);
        ResolveAlertEndpoint.Map(app);
        ListRulesEndpoint.Map(app);
        ListAlertsEndpoint.Map(app);
        ListSecurityAlertsEndpoint.Map(app);
        AcknowledgeSecurityAlertEndpoint.Map(app);
        ResolveSecurityAlertEndpoint.Map(app);
        AlertSettingsEndpoints.Map(app);
        return app;
    }
}
