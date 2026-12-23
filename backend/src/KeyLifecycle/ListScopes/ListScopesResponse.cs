namespace ApiKeyManagement.KeyLifecycle.ListScopes;

/// <summary>api-spec.md §3.2.11.</summary>
public record ListScopesResponse(IReadOnlyList<ScopeView> Data);

public record ScopeView(string Name, bool RequiresSignature);
