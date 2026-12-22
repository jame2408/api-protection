using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TenantManagement.Application;
using ApiKeyManagement.TenantManagement.CreateTenant;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.TenantManagement;

public static class TenantManagementModule
{
    public static IServiceCollection AddTenantManagementModule(this IServiceCollection services)
    {
        services.AddScoped<IConsumerValidator, ConsumerValidatorService>();
        services.AddScoped<ICreateTenantHandler, CreateTenantHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapTenantManagementEndpoints(this IEndpointRouteBuilder app)
    {
        CreateTenantEndpoint.Map(app);
        return app;
    }
}
