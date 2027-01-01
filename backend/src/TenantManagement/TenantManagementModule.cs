using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TenantManagement.Application;
using ApiKeyManagement.TenantManagement.CreateTenant;
using ApiKeyManagement.TenantManagement.GetConsumer;
using ApiKeyManagement.TenantManagement.GetTenant;
using ApiKeyManagement.TenantManagement.ListConsumers;
using ApiKeyManagement.TenantManagement.ListTenants;
using ApiKeyManagement.TenantManagement.ReactivateTenant;
using ApiKeyManagement.TenantManagement.RegisterConsumer;
using ApiKeyManagement.TenantManagement.SuspendTenant;
using ApiKeyManagement.TenantManagement.UpdateConsumer;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.TenantManagement;

public static class TenantManagementModule
{
    // 只列本 BC 獨有的碼；共用碼由 SharedWeb 內建（ADR-031 §2）。
    private static readonly FailureStatusMap FailureStatuses = new(new Dictionary<string, FailureStatus>
    {
        [TenantManagementFailureCodes.TenantNameDuplicate] =
            new(StatusCodes.Status409Conflict, "Tenant Name Duplicate"),
        [TenantManagementFailureCodes.ConsumerNameDuplicate] =
            new(StatusCodes.Status409Conflict, "Consumer Name Duplicate"),
        [ConsumerValidationFailureCodes.TenantNotFound] = new(StatusCodes.Status404NotFound, "Tenant Not Found"),
        [ConsumerValidationFailureCodes.TenantSuspended] = new(StatusCodes.Status403Forbidden, "Tenant Suspended"),
    });

    public static IServiceCollection AddTenantManagementModule(this IServiceCollection services)
    {
        services.AddSingleton(FailureStatuses);
        services.AddSingleton(TenantManagementErrorGuide.Instance);
        services.AddScoped<IConsumerValidator, ConsumerValidatorService>();
        services.AddScoped<ICreateTenantHandler, CreateTenantHandler>();
        services.AddScoped<ISuspendTenantHandler, SuspendTenantHandler>();
        services.AddScoped<IReactivateTenantHandler, ReactivateTenantHandler>();
        services.AddScoped<IRegisterConsumerHandler, RegisterConsumerHandler>();
        services.AddScoped<IUpdateConsumerHandler, UpdateConsumerHandler>();
        services.AddScoped<IGetTenantHandler, GetTenantHandler>();
        services.AddScoped<IListTenantsHandler, ListTenantsHandler>();
        services.AddScoped<IListConsumersHandler, ListConsumersHandler>();
        services.AddScoped<IGetConsumerHandler, GetConsumerHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapTenantManagementEndpoints(this IEndpointRouteBuilder app)
    {
        CreateTenantEndpoint.Map(app);
        SuspendTenantEndpoint.Map(app);
        ReactivateTenantEndpoint.Map(app);
        RegisterConsumerEndpoint.Map(app);
        UpdateConsumerEndpoint.Map(app);
        GetTenantEndpoint.Map(app);
        ListTenantsEndpoint.Map(app);
        ListConsumersEndpoint.Map(app);
        GetConsumerEndpoint.Map(app);
        return app;
    }
}
