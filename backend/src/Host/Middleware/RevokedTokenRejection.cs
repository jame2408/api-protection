using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Authentication;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// Refuses a signed-out token (api-spec.md §3.8.3). Runs after <see cref="ManagementRateLimiting"/>, so
/// that a limited request never reaches the database, whose connections validate-key needs too.
/// Nothing is cached, and a lookup that fails lets nothing through.
/// </summary>
public sealed class RevokedTokenRejection(ISecurityEventRecorder events) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (!MayBeSignedOut(context) || !await IsRevokedAsync(context))
        {
            await next(context);
            return;
        }

        events.Record(HttpSecurityEvents.From(context, SecurityEventTypes.TokenRejected, "revoked"));
        context.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
        await ApiProblem.FromFailure(
                FailureProvider.CreateFailure(HostMiddlewareFailureCodes.TokenRevoked), context)
            .ExecuteAsync(context);
    }

    // 只有人會登出：系統帳號（含 validate-key 熱路徑）不多任何查詢。不限速的端點只給系統帳號，人的權杖
    // 打上去由角色擋下，不能讓它在那裡不受限地查資料庫；兼有系統角色的擋不下，所以要查。
    private static bool MayBeSignedOut(HttpContext context)
    {
        if (context.GetEndpoint() is not RouteEndpoint endpoint)
            return false;

        var person = false;
        var machine = false;
        foreach (var role in context.User.FindAll("role"))
        {
            if (MachineRoles.All.Contains(role.Value))
                machine = true;
            else
                person = true;
        }

        return person
               && (machine || endpoint.Metadata.GetMetadata<RateLimitMetadata>()?.Class != RateLimitClass.Exempt);
    }

    private static async Task<bool> IsRevokedAsync(HttpContext context)
    {
        var token = await context.GetTokenAsync("access_token");

        return await context.RequestServices.GetRequiredService<IRevokedTokens>()
            .IsRevokedAsync(token!, context.RequestAborted);
    }
}
