using ApiKeyManagement.Audit.CreateConsoleSession;
using ApiKeyManagement.Audit.EndConsoleSession;
using ApiKeyManagement.Audit.GetAuditExport;
using ApiKeyManagement.Audit.ProcessAuditExports;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.Audit.RequestAuditExport;
using ApiKeyManagement.Audit.SearchAuditLogs;
using ApiKeyManagement.Audit.SearchSecurityEvents;
using ApiKeyManagement.Audit.SignOutUser;
using ApiKeyManagement.SharedWeb;
using MassTransit;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.Audit;

public static class AuditModule
{
    // 只列本 BC 獨有的碼；共用碼由 SharedWeb 內建（ADR-031 §2）。
    private static readonly FailureStatusMap FailureStatuses = new(new Dictionary<string, FailureStatus>
    {
        [RequestAuditExportFailureCodes.ExportLimitExceeded] =
            new(StatusCodes.Status409Conflict, "Export Limit Exceeded"),
    });

    public static IServiceCollection AddAuditModule(this IServiceCollection services)
    {
        services.AddSingleton(FailureStatuses);
        services.AddSingleton(AuditErrorGuide.Instance);
        services.AddScoped<IRecordAuditEntryHandler, RecordAuditEntryHandler>();
        services.AddScoped<ISearchAuditLogsHandler, SearchAuditLogsHandler>();
        services.AddScoped<IRequestAuditExportHandler, RequestAuditExportHandler>();
        services.AddScoped<IProcessAuditExportsHandler, ProcessAuditExportsHandler>();
        services.AddScoped<IGetAuditExportHandler, GetAuditExportHandler>();
        services.AddScoped<ISearchSecurityEventsHandler, SearchSecurityEventsHandler>();
        services.AddScoped<ISignOutUserHandler, SignOutUserHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        SearchAuditLogsEndpoint.Map(app);
        RequestAuditExportEndpoint.Map(app);
        GetAuditExportEndpoint.Map(app);
        SearchSecurityEventsEndpoint.Map(app);
        CreateConsoleSessionEndpoint.Map(app);
        EndConsoleSessionEndpoint.Map(app);
        SignOutUserEndpoint.Map(app);
        return app;
    }

    public static void AddAuditConsumers(this IBusRegistrationConfigurator bus)
        => bus.AddConsumer<AuditDomainEventConsumer>();
}
