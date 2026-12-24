namespace ApiKeyManagement.Audit.ProcessAuditExports;

public record ProcessAuditExportsResponse(int Completed, int Failed = 0)
{
    /// <summary>What went wrong in this round's failed attempts, for the caller to log.</summary>
    public IReadOnlyList<Exception> Errors { get; init; } = [];
}
