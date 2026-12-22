using ApiKeyManagement.Monitoring;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.ResolveAlert;
using ApiKeyManagement.SharedKernel.Domain;
using FluentAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Alert cases that no .feature scenario exercises.</summary>
public class AlertHandlerTests
{
    [Fact]
    public async Task Resolve_OfAnUnknownAlert_IsNotFound()
    {
        var handler = new ResolveAlertHandler(new NoAlerts(), TimeProvider.System);

        var result = await handler.HandleAsync(new ResolveAlertCommand(
            "tenant", Guid.NewGuid(), new Actor(ActorType.User, "admin", "admin"), "done"));

        result.Error.Code.Should().Be(MonitoringFailureCodes.NotFound);
    }

    private sealed class NoAlerts : ISecurityAlertRepository
    {
        public Task<SecurityAlert?> GetAsync(Guid alertId, string tenantId, CancellationToken cancel = default)
            => Task.FromResult<SecurityAlert?>(null);

        public void Add(SecurityAlert alert) => throw new NotSupportedException();

        public Task<bool> ExistsSinceAsync(
            Guid ruleId, Guid keyId, DateTimeOffset since, CancellationToken cancel = default)
            => throw new NotSupportedException();

        public Task SaveChangesAsync(CancellationToken cancel = default) => Task.CompletedTask;
    }
}
