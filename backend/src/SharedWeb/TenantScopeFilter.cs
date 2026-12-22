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
/// Rejects tenant-bound actors reaching outside their own tenant (api-spec.md §2.1, ADR-033 §2).
/// Runs before any handler, so the 403 says nothing about whether the resource exists.
/// </summary>
public sealed class TenantScopeFilter : IEndpointFilter
{
    private static readonly string[] TenantBoundRoles = ["TenantAdmin", "Consumer"];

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
        if (!TenantBoundRoles.Any(user.IsInRole))
        {
            return true;
        }

        return MatchesClaim(user, route, "tenantId")
               && (!user.IsInRole("Consumer") || MatchesClaim(user, route, "consumerId"));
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
