using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Only the platform roles cross tenants; a role nobody listed stays inside its own.</summary>
public class TenantScopeFilterTests
{
    [Theory]
    [InlineData("PlatformAdmin")]
    [InlineData("SecurityAdmin")]
    [InlineData("System")]
    [InlineData("KeyValidator")]
    [InlineData("LeakReporter")]
    [InlineData("KeyLocker")]
    public async Task PlatformRole_ReachesAnyTenant(string role)
        => (await IsAllowedAsync([role], claimedTenant: null)).Should().BeTrue();

    [Theory]
    [InlineData("Auditor", "tenant-A", true)]
    [InlineData("Auditor", "tenant-B", false)]
    [InlineData("Auditor", null, false)]
    [InlineData("platformadmin", null, false)]
    public async Task UnknownRole_IsTenantBound(string role, string? claimedTenant, bool allowed)
        => (await IsAllowedAsync([role], claimedTenant)).Should().Be(allowed);

    [Theory]
    [InlineData("SecurityAdmin", "TenantAdmin")]
    [InlineData("System", "Auditor")]
    public async Task PlatformRole_MixedWithAnother_IsTenantBound(string platform, string other)
        => (await IsAllowedAsync([platform, other], claimedTenant: "tenant-B")).Should().BeFalse();

    [Fact]
    public async Task ActorWithoutRole_IsTenantBound()
        => (await IsAllowedAsync([], claimedTenant: null)).Should().BeFalse();

    [Theory]
    [InlineData("SecurityAdmin", 1)]
    [InlineData("KeyValidator", 0)]
    [InlineData("LeakReporter", 0)]
    [InlineData("KeyLocker", 0)]
    [InlineData("System", 0)]
    public async Task OnlyPeople_AreRecordedAsReachingATenant(string role, int recorded)
    {
        var recorder = new Recorder();
        await using var services = new ServiceCollection()
            .AddSharedWeb().AddSingleton<ISecurityEventRecorder>(recorder).BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", role)], "test", "sub", "role")),
        };
        http.Request.RouteValues["tenantId"] = "tenant-A";
        http.SetEndpoint(new RouteEndpoint(
            _ => Task.CompletedTask, RoutePatternFactory.Parse("/api/v1/tenants/{tenantId}/keys"), 0, null, null));

        await new TenantScopeFilter().InvokeAsync(
            EndpointFilterInvocationContext.Create(http), _ => ValueTask.FromResult<object?>(null));

        recorder.Events.Should().HaveCount(recorded);
    }

    private sealed class Recorder : ISecurityEventRecorder
    {
        public List<SecurityEvent> Events { get; } = [];

        public void Record(SecurityEvent securityEvent) => Events.Add(securityEvent);
    }

    private static async Task<bool> IsAllowedAsync(string[] roles, string? claimedTenant)
    {
        var claims = roles.Select(role => new Claim("role", role)).ToList();
        if (claimedTenant is not null)
            claims.Add(new Claim("tenantId", claimedTenant));
        await using var services = new ServiceCollection().AddSharedWeb().BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test", "sub", "role")),
        };
        http.Request.RouteValues["tenantId"] = "tenant-A";
        var allowed = false;

        await new TenantScopeFilter().InvokeAsync(
            EndpointFilterInvocationContext.Create(http),
            _ =>
            {
                allowed = true;
                return ValueTask.FromResult<object?>(null);
            });

        return allowed;
    }
}
