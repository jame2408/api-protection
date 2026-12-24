using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;

public sealed record EvaluateSecurityAlertsResponse(int AlertsRaised)
{
    /// <summary>What went wrong in this round, one per rule that failed, for the caller to log.</summary>
    public IReadOnlyList<Exception> Errors { get; init; } = [];
}

public interface IEvaluateSecurityAlertsHandler
{
    Task<Result<EvaluateSecurityAlertsResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}
