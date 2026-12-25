using ApiKeyManagement.Audit.CreateConsoleSession;
using ApiKeyManagement.KeyLifecycle.RotateKey;
using ApiKeyManagement.KeyLifecycle.ValidateKey;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>How an endpoint differs from the ordinary ones under <see cref="ManagementRateLimiting"/>.</summary>
public enum RateLimitClass
{
    /// <summary>Also counted against the smaller allowance for costly operations.</summary>
    Heavy,

    /// <summary>
    /// Counted per token, in an allowance the size of the ordinary one: whoever holds a copy of one session
    /// must not be able to keep the user from signing out of it, or of a later one.
    /// </summary>
    SignOut,

    /// <summary>Never limited.</summary>
    Exempt,
}

public sealed record RateLimitMetadata(RateLimitClass Class);

/// <summary>The one list of endpoints that are not ordinary (api-spec.md §2.8).</summary>
public static class RateLimitClasses
{
    private static readonly Dictionary<(string Method, string Route), RateLimitClass> Listed = new()
    {
        [("POST", "/api/v1/tenants/{tenantId}/consumers/{consumerId}/keys")] = RateLimitClass.Heavy,
        [("POST", RotateKeyEndpoint.Route)] = RateLimitClass.Heavy,
        [("POST", "/api/v1/tenants/{tenantId}/audit-logs/export")] = RateLimitClass.Heavy,
        [("GET", "/api/v1/tenants/{tenantId}/audit-logs/exports/{exportId}")] = RateLimitClass.Heavy,
        [("POST", "/api/v1/tenants/{tenantId}/consumers")] = RateLimitClass.Heavy,
        [("POST", "/api/v1/tenants/{tenantId}/teams")] = RateLimitClass.Heavy,
        [("POST", "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/scopes")] = RateLimitClass.Heavy,
        [("POST", "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/access-requests")] = RateLimitClass.Heavy,
        [("POST", "/api/v1/admin/users/sign-out")] = RateLimitClass.Heavy,
        [("DELETE", CreateConsoleSessionEndpoint.Route)] = RateLimitClass.SignOut,
        // 系統帳號端點：擋下鎖定或驗證的代價高於濫用。
        [("POST", ValidateKeyEndpoint.Route)] = RateLimitClass.Exempt,
        [("POST", "/internal/security/leaked-keys")] = RateLimitClass.Exempt,
        [("POST", "/internal/keys/{keyId}/lock")] = RateLimitClass.Exempt,
    };

    /// <summary>Attaches <see cref="RateLimitMetadata"/> to the listed endpoints of the group.</summary>
    public static void AddRateLimitClasses(this RouteGroupBuilder group)
        => ((IEndpointConventionBuilder)group).Finally(endpoint =>
        {
            if (endpoint is not RouteEndpointBuilder { RoutePattern.RawText: { } route })
                return;

            var methods = endpoint.Metadata.OfType<IHttpMethodMetadata>().LastOrDefault()?.HttpMethods ?? [];
            foreach (var method in methods)
            {
                if (Listed.TryGetValue((method, route), out var listed))
                    endpoint.Metadata.Add(new RateLimitMetadata(listed));
            }
        });
}
