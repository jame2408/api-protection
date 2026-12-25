using ApiKeyManagement.Monitoring;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.ResolveAlert;
using ApiKeyManagement.SharedKernel.Domain;
using AwesomeAssertions;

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

    [Theory]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void Resolve_BoundsTheResolutionLength(int length, bool accepted)
    {
        var alert = SecurityAlert.Raise(
            "tenant", Guid.NewGuid(), Guid.NewGuid(), Severity.High,
            new AlertDetails("AUTH_FAILURE_RATE", 1, 2, TimeSpan.FromMinutes(5)), DateTimeOffset.UnixEpoch);

        var result = alert.Resolve("admin", new string('a', length), DateTimeOffset.UnixEpoch);

        result.IsSuccess.Should().Be(accepted);
        if (!accepted)
            result.Error.Code.Should().Be("VALIDATION_ERROR:resolution_too_long");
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

        public void DiscardChanges() { }
    }
}
