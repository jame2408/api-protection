using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.Audit.SearchAuditLogs;
using MassTransit;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.Audit;

public static class AuditModule
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services)
    {
        services.AddScoped<IRecordAuditEntryHandler, RecordAuditEntryHandler>();
        services.AddScoped<ISearchAuditLogsHandler, SearchAuditLogsHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        SearchAuditLogsEndpoint.Map(app);
        return app;
    }

    public static void AddAuditConsumers(this IBusRegistrationConfigurator bus)
        => bus.AddConsumer<AuditDomainEventConsumer>();
}
