namespace ApiKeyManagement.Monitoring.EvaluateDetectionRules;

public sealed record EvaluateDetectionRulesResponse(int AlertsRaised)
{
    /// <summary>What went wrong in this round, one per rule that failed, for the caller to log.</summary>
    public IReadOnlyList<Exception> Errors { get; init; } = [];
}
