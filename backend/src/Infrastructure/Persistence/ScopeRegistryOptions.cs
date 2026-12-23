namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>
/// The scopes keys may be created with (PRD R-GOV-03). There is no admin endpoint yet: who owns a
/// scope is still open (ADR-027), so deployments declare them in configuration.
/// </summary>
public sealed class ScopeRegistryOptions
{
    public const string SectionName = "ScopeRegistry";
    public const int MaxNameLength = 200;

    public string[] Scopes { get; set; } = [];
}
