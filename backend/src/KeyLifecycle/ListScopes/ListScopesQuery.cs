namespace ApiKeyManagement.KeyLifecycle.ListScopes;

/// <param name="SeesAll">Platform roles; anyone else sees unowned scopes and their own tenant's.</param>
public record ListScopesQuery(string? TenantId, bool SeesAll);
