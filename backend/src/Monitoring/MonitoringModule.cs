using ApiKeyManagement.Monitoring.CreateDetectionRule;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.Monitoring;

public static class MonitoringModule
{
    public static IServiceCollection AddMonitoringModule(this IServiceCollection services)
    {
        services.AddScoped<ICreateDetectionRuleHandler, CreateDetectionRuleHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapMonitoringEndpoints(this IEndpointRouteBuilder app)
    {
        CreateDetectionRuleEndpoint.Map(app);
        return app;
    }
}
