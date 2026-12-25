using ApiKeyManagement.SharedWeb;
using AwesomeAssertions;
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

    [Theory]
    [InlineData("KeyValidator", "/api/internal/v1/validate-key")]
    [InlineData("LeakReporter", "/internal/security/leaked-keys")]
    [InlineData("KeyLocker", "/internal/keys/{keyId}/lock")]
    public void A_Machine_Role_Is_Admitted_By_One_Endpoint_Only(string role, string route)
        => ApiEndpoints()
            .Where(e => e.Metadata.GetOrderedMetadata<AuthorizationPolicy>()
                .SelectMany(p => p.Requirements)
                .OfType<RolesAuthorizationRequirement>()
                .All(r => r.AllowedRoles.Contains(role)))
            .Select(e => e.RoutePattern.RawText)
            .Should().Equal(route);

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
