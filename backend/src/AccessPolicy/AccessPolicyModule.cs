using ApiKeyManagement.AccessPolicy.Application;
using ApiKeyManagement.AccessPolicy.GetPolicy;
using ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;
using ApiKeyManagement.AccessPolicy.UpdateRateLimit;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.AccessPolicy;

public static class AccessPolicyModule
{
    // 只列本 BC 獨有的碼；共用碼由 SharedWeb 內建（ADR-031 §2）。
    private static readonly FailureStatusMap FailureStatuses = new(new Dictionary<string, FailureStatus>
    {
        [AccessPolicyFailureCodes.PolicyAlreadyExists] = new(StatusCodes.Status409Conflict, "Policy Already Exists"),
        [AccessPolicyFailureCodes.SourcePolicyNotFound] = new(StatusCodes.Status409Conflict, "Policy Not Found"),
        [PolicyFailureCodes.WildcardCidrForbidden] =
            new(StatusCodes.Status422UnprocessableEntity, "Wildcard CIDR Forbidden"),
        [PolicyFailureCodes.BurstLimitInvalid] =
            new(StatusCodes.Status422UnprocessableEntity, "Burst Limit Invalid"),
    });

    public static IServiceCollection AddAccessPolicyModule(this IServiceCollection services)
    {
        services.AddSingleton(FailureStatuses);
        services.AddSingleton(AccessPolicyErrorGuide.Instance);
        services.AddScoped<IAccessPolicyService, AccessPolicyService>();
        services.AddScoped<PolicyUpdateGuard>();
        services.AddScoped<IUpdateIpAllowlistHandler, UpdateIpAllowlistHandler>();
        services.AddScoped<IUpdateRateLimitHandler, UpdateRateLimitHandler>();
        services.AddScoped<IGetPolicyHandler, GetPolicyHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapAccessPolicyEndpoints(this IEndpointRouteBuilder app)
    {
        UpdateIpAllowlistEndpoint.Map(app);
        UpdateRateLimitEndpoint.Map(app);
        GetPolicyEndpoint.Map(app);
        return app;
    }
}
