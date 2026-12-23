namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>
/// The platform's own scopes, approved and owned by nobody (PRD R-GOV-03). Teams register theirs
/// through the API, pending approval (ADR-035 §6).
/// </summary>
public sealed class ScopeRegistryOptions
{
    public const string SectionName = "ScopeRegistry";
    public const int MaxNameLength = 200;

    public string[] Scopes { get; set; } = [];
}
