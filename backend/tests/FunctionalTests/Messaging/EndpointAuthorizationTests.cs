using ApiKeyManagement.SharedWeb;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// ADR-033 Implementation Rules 1–2: a new endpoint without a role policy, or a tenant route
/// outside the tenant-scoped group, fails here.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public class EndpointAuthorizationTests(MessagingFixture fixture)
{
    private RouteEndpoint[] ApiEndpoints()
        => fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal)
                        || e.RoutePattern.RawText!.StartsWith("/internal/", StringComparison.Ordinal))
            .ToArray();

    [Fact]
    public void Every_Api_Endpoint_Requires_A_Role()
    {
        var endpoints = ApiEndpoints();

        var offenders = endpoints
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null
                        || !e.Metadata.GetOrderedMetadata<AuthorizationPolicy>()
                            .SelectMany(p => p.Requirements)
                            .OfType<RolesAuthorizationRequirement>()
                            .Any())
            .Select(e => e.RoutePattern.RawText);

        endpoints.Should().NotBeEmpty();
        offenders.Should().BeEmpty();
    }

    [Fact]
    public void Every_Tenant_Route_Is_Tenant_Scoped()
    {
        var tenantRoutes = ApiEndpoints()
            .Where(e => e.RoutePattern.RawText!.Contains("{tenantId}", StringComparison.Ordinal))
            .ToArray();

        var offenders = tenantRoutes
            .Where(e => e.Metadata.GetMetadata<TenantScopedMetadata>() is null)
            .Select(e => e.RoutePattern.RawText);

        tenantRoutes.Should().NotBeEmpty();
        offenders.Should().BeEmpty();
    }
}
