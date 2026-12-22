using ApiKeyManagement.Audit.RecordAuditEntry;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.Audit;

public static class AuditModule
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services)
    {
        services.AddScoped<IRecordAuditEntryHandler, RecordAuditEntryHandler>();
        return services;
    }

    public static void AddAuditConsumers(this IBusRegistrationConfigurator bus)
        => bus.AddConsumer<AuditDomainEventConsumer>();
}
