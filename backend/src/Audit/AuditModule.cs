using ApiKeyManagement.Audit.GetAuditExport;
using ApiKeyManagement.Audit.ProcessAuditExports;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.Audit.RequestAuditExport;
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
        services.AddScoped<IRequestAuditExportHandler, RequestAuditExportHandler>();
        services.AddScoped<IProcessAuditExportsHandler, ProcessAuditExportsHandler>();
        services.AddScoped<IGetAuditExportHandler, GetAuditExportHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        SearchAuditLogsEndpoint.Map(app);
        RequestAuditExportEndpoint.Map(app);
        GetAuditExportEndpoint.Map(app);
        return app;
    }

    public static void AddAuditConsumers(this IBusRegistrationConfigurator bus)
        => bus.AddConsumer<AuditDomainEventConsumer>();
}
