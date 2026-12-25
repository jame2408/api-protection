using System.Globalization;
using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Authentication;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// Refuses a signed-out token, or one of a signed-out user (api-spec.md §3.8.3, §3.8.4). Runs after
/// <see cref="ManagementRateLimiting"/>, so that a limited request never reaches the database, whose
/// connections validate-key needs too. Nothing is cached, and a lookup that fails lets nothing through.
/// </summary>
public sealed class RevokedTokenRejection(ISecurityEventRecorder events, RefusedTokens refused) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var refusal = MayBeSignedOut(context) ? await CheckAsync(context) : TokenRefusal.None;
        if (refusal == TokenRefusal.None)
        {
            await next(context);
            return;
        }

        var reason = refusal == TokenRefusal.UserSignedOut ? "signed_out" : "revoked";
        await RememberAsync(context, reason);
        events.Record(HttpSecurityEvents.From(context, SecurityEventTypes.TokenRejected, reason));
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

    // 之後同一權杖的請求不再扣本人的限速額度（ManagementRateLimiting）。
    private async Task RememberAsync(HttpContext context, string reason)
    {
        var session = (await context.AuthenticateAsync()).Properties!;
        // 多留時鐘容許值：過期後的一段時間內仍可能通過驗證。
        refused.Remember(
            session.GetTokenValue("access_token")!, reason,
            (session.ExpiresUtc ?? DateTimeOffset.MaxValue.AddDays(-1)).AddMinutes(5));
    }

    private static async Task<TokenRefusal> CheckAsync(HttpContext context)
    {
        var token = await context.GetTokenAsync("access_token");

        return await context.RequestServices.GetRequiredService<IRevokedTokens>().CheckAsync(
            token!, context.User.FindFirst("sub")!.Value, IssuedAt(context.User), context.RequestAborted);
    }

    // 讀不懂的 iat 視同沒有：有登出紀錄時一律拒絕。
    private static DateTimeOffset? IssuedAt(ClaimsPrincipal user)
        => double.TryParse(user.FindFirst("iat")?.Value, CultureInfo.InvariantCulture, out var seconds)
           && seconds is >= 0 and <= 253_402_300_799
            ? DateTimeOffset.UnixEpoch.AddSeconds(seconds)
            : null;
}
