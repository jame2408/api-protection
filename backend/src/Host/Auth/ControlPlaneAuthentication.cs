using System.Globalization;
using System.Security.Claims;
using ApiKeyManagement.Api.Health;
using ApiKeyManagement.Infrastructure;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ApiKeyManagement.Api.Auth;

/// <summary>
/// Control-plane JWT authentication: an external IdP when <c>Jwt:Authority</c> is set (ADR-036),
/// otherwise the symmetric <c>Jwt:SigningKey</c> (ADR-024). <c>RequiredConfiguration</c> has
/// already rejected a host configured with both or neither.
/// </summary>
public static class ControlPlaneAuthentication
{
    /// <summary>The subject names the actor in the audit trail, which holds this many characters.</summary>
    private const int MaxSubjectLength = 200;

    private const string Challenge = "Bearer realm=\"apikeymgmt\"";

    // RFC 9068 §2.1 的兩種寫法；"JWT" 是多數 IdP 的預設，只有要求 access token 型別時才拒收。
    private static readonly string[] AccessTokenTypes = ["at+jwt", "application/at+jwt"];

    public static bool HasUsableSubject(ClaimsPrincipal principal)
        => principal.FindFirst("sub")?.Value is { Length: <= MaxSubjectLength } subject
           && !string.IsNullOrWhiteSpace(subject);

    /// <returns>The token's <c>iat</c>; null when it has none that reads as a time.</returns>
    public static DateTimeOffset? IssuedAt(ClaimsPrincipal principal)
        => double.TryParse(principal.FindFirst("iat")?.Value, CultureInfo.InvariantCulture, out var seconds)
           && seconds is >= 0 and <= 253_402_300_799
            ? DateTimeOffset.UnixEpoch.AddSeconds(seconds)
            : null;

    /// <summary>A token with any role that is not a machine's.</summary>
    public static bool IsAPersonsToken(ClaimsPrincipal principal)
        => !principal.FindAll("role").All(role => MachineRoles.All.Contains(role.Value));

    // 強制登出以簽發時間判定，紀錄只保存一段時間：人員權杖不能沒有 iat，也不能比紀錄活得久。
    // 不查資料庫；機器帳號不能被強制登出，不受限。
    private static bool IsAPersonsTokenOfUnknownOrTooGreatAge(TokenValidatedContext context)
    {
        var principal = context.Principal!;
        if (!IsAPersonsToken(principal))
            return false;

        var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();

        return IssuedAt(principal) is not { } issuedAt || issuedAt < now - SignOutPolicy.MaxTokenAge;
    }

    private const int MinSigningKeySize = 384;

    // 不收 ES256（ADR-055：P-256 停用）。
    private static readonly string[] AsymmetricAlgorithms =
    [
        SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512,
        SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.RsaSsaPssSha384, SecurityAlgorithms.RsaSsaPssSha512,
        SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512,
    ];

    public static IServiceCollection AddControlPlaneAuthentication(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var authority = configuration["Jwt:Authority"];
        var oidc = !string.IsNullOrWhiteSpace(authority);
        // 啟動時就讀好：在下面的委派裡讀，要到第一個請求才發生，設定可能已經不同。
        var agents = AgentClients.From(configuration);

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // MapInboundClaims defaults to true and would rename "sub"/"role" to XML-schema URIs,
                // breaking Actor.FromClaims and the RoleClaimType below — keep raw JWT claim names.
                options.MapInboundClaims = false;

                var admit = oidc
                    ? UseIdentityProvider(options, configuration, environment, authority!)
                    : UseSigningKey(options, configuration);
                UseEvents(options, RequiredConfiguration.RequiresAccessTokenType(configuration), admit, agents);
            });

        if (oidc)
        {
            IssuerCheckedMetadata.Use(services, authority!);
            services.AddSingleton<OidcSigningKeys>();
            services.AddHostedService(provider => provider.GetRequiredService<OidcSigningKeys>());
            services.AddHealthChecks()
                .AddCheck<OidcSigningKeysHealthCheck>("signing-keys", tags: [HealthEndpoints.ReadinessTag]);
        }

        return services;
    }

    public static IApplicationBuilder UseSigningKeyGate(this IApplicationBuilder app)
        => app.ApplicationServices.GetService<OidcSigningKeys>() is null
            ? app
            : app.UseMiddleware<OidcSigningKeysGate>();

    // 兩種驗證模式的權杖都在驗證完成、claim 已是本系統名稱之後經過這裡。
    private static void RefuseRetiredRole(TokenValidatedContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<LegacySystemRole>().Admits(context.Principal!))
            context.Fail("The System role is no longer accepted.");
    }

    private static void UseEvents(
        JwtBearerOptions options, bool requireAccessTokenType, Action<TokenValidatedContext> admit,
        AgentClients? agents)
    {
        options.Challenge = Challenge;
        // 例外訊息可能引述權杖內容，不回給呼叫端。
        options.IncludeErrorDetails = false;
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (!HasAcceptableType((JsonWebToken)context.SecurityToken, requireAccessTokenType))
                {
                    context.Fail("The typ header names another kind of token.");
                    return Task.CompletedTask;
                }

                admit(context);
                if (context.Result is null && IsAPersonsTokenOfUnknownOrTooGreatAge(context))
                    context.Fail("The token does not say when it was issued, or was issued too long ago.");

                if (context.Result is null)
                {
                    AgentClients.RemoveClaimedMarks(context.Principal!);
                    agents?.Identify(context);
                }

                return Task.CompletedTask;
            },
            // 關掉錯誤細節後框架連 error 都不寫；沒帶權杖時本來就不該有。
            OnChallenge = context =>
            {
                if (context.AuthenticateFailure is not null)
                    context.Error = "invalid_token";

                return Task.CompletedTask;
            }
        };
    }

    // 別種用途的 JWT（例如 logout token）即使簽章與 audience 都對，也不是存取權杖。
    private static bool HasAcceptableType(JsonWebToken token, bool requireAccessTokenType)
    {
        if (!token.TryGetHeaderValue<object>("typ", out var value))
            return !requireAccessTokenType;

        return value is string type
               && (AccessTokenTypes.Contains(type, StringComparer.OrdinalIgnoreCase)
                   || (!requireAccessTokenType && type.Equals("JWT", StringComparison.OrdinalIgnoreCase)));
    }

    private static Action<TokenValidatedContext> UseSigningKey(JwtBearerOptions options, IConfiguration configuration)
    {
        var audience = configuration["Jwt:Audience"];
        options.TokenValidationParameters = new TokenValidationParameters
        {
            // issuer intentionally unvalidated (single symmetric signer; ADR-024).
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(configuration["Jwt:SigningKey"]!)),
            // 金鑰較長時函式庫也會收 HS384／HS512；只收約定的那一種。
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            ValidateIssuer = false,
            ValidateAudience = !string.IsNullOrWhiteSpace(audience),
            ValidAudience = audience,
            NameClaimType = "sub",
            RoleClaimType = "role"
        };

        return context =>
        {
            if (!HasUsableSubject(context.Principal!))
                context.Fail("The token does not carry a usable sub claim.");
            else
                RefuseRetiredRole(context);
        };
    }

    private static Action<TokenValidatedContext> UseIdentityProvider(
        JwtBearerOptions options, IConfiguration configuration, IHostEnvironment environment, string authority)
    {
        options.Authority = authority;
        options.Audience = configuration["Jwt:Audience"];
        // 預設 60 秒；IdP 無回應時不能讓請求與重試卡這麼久。
        options.BackchannelTimeout = TimeSpan.FromSeconds(10);
        options.RequireHttpsMetadata = !environment.IsDevelopment();
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            // 只收非對稱演算法：公鑰是公開的，不能讓它（或 IdP 誤發佈的對稱金鑰）當 HMAC 祕密。
            ValidAlgorithms = AsymmetricAlgorithms,
            // 函式庫不核對曲線與演算法：P-256 金鑰簽的權杖，標頭寫 ES384 也會通過。RSA 金鑰都遠大於此。
            IssuerSigningKeyValidator = (key, _, _) => key.KeySize >= MinSigningKeySize,
            // issuer 以 discovery 回報的值比對。
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            NameClaimType = "sub",
            RoleClaimType = "role"
        };

        var names = OidcClaimNames.From(configuration);
        return context =>
        {
            if (OidcClaims.Normalize(context.Principal!, names) is { } principal)
            {
                context.Principal = principal;
                RefuseRetiredRole(context);
            }
            else
            {
                context.Fail("The token does not carry a usable sub, role, tenantId or consumerId claim.");
            }
        };
    }
}
