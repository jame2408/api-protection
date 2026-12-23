using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.SharedWeb;

/// <summary>Marks endpoints guarded by <see cref="TenantScopeFilter"/> so tests can find gaps.</summary>
public sealed class TenantScopedMetadata
{
    public static readonly TenantScopedMetadata Instance = new();
}

/// <summary>
/// Rejects every actor without a platform role reaching outside their own tenant (api-spec.md §2.1, ADR-033 §2).
/// Runs before any handler, so the 403 says nothing about whether the resource exists.
/// </summary>
public sealed class TenantScopeFilter : IEndpointFilter
{
    // design-doc §8.1：跨租戶只限平台級角色。反向列舉，新角色忘了登記時預設受限。
    private static readonly string[] PlatformRoles = ["PlatformAdmin", "SecurityAdmin", "System"];

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;

        return IsWithinScope(http.User, http.Request.RouteValues)
            ? next(context)
            : ValueTask.FromResult<object?>(ApiProblem.FromFailure(
                FailureProvider.CreateFailure(ApiProblem.ForbiddenCode), http));
    }

    private static bool IsWithinScope(ClaimsPrincipal user, RouteValueDictionary route)
    {
        if (IsPlatformOnly(user))
        {
            return true;
        }

        return MatchesClaim(user, route, "tenantId")
               && (!user.IsInRole("Consumer") || MatchesClaim(user, route, "consumerId"));
    }

    // 混有其他角色時不放行。
    private static bool IsPlatformOnly(ClaimsPrincipal user)
    {
        var roles = user.Identities.SelectMany(i => i.FindAll(i.RoleClaimType)).ToList();

        return roles.Count > 0
               && roles.TrueForAll(role => PlatformRoles.Contains(role.Value, StringComparer.Ordinal));
    }

    // 路由沒有該參數就無從比對；有參數而缺 claim 一律拒絕。
    private static bool MatchesClaim(ClaimsPrincipal user, RouteValueDictionary route, string name)
        => !route.TryGetValue(name, out var value)
           || string.Equals(value as string, user.FindFirst(name)?.Value, StringComparison.Ordinal);
}

public static class TenantScopeExtensions
{
    /// <summary>Every endpoint mapped on the returned group is tenant-scoped.</summary>
    public static RouteGroupBuilder MapTenantScopedGroup(this IEndpointRouteBuilder app)
        => app.MapGroup(string.Empty)
            .AddEndpointFilter<TenantScopeFilter>()
            .WithMetadata(TenantScopedMetadata.Instance);
}
