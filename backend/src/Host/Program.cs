using System.Text.Json.Serialization;
using ApiKeyManagement.Api.Health;
using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.AccessPolicy;
using ApiKeyManagement.Audit;
using ApiKeyManagement.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle;
using ApiKeyManagement.Monitoring;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TenantManagement;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

RequiredConfiguration.Validate(builder.Configuration);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSharedWeb();
builder.Services.AddReadinessChecks();
// ADR-032 §3: each BC that consumes events passes its registration method here.
builder.Services.AddMessaging(builder.Configuration, AuditModule.AddAuditConsumers, MonitoringModule.AddMonitoringConsumers);
builder.Services.AddBackgroundJobs(builder.Configuration);
builder.Services.AddTenantManagementModule();
builder.Services.AddKeyLifecycleModule();
builder.Services.AddAccessPolicyModule();
builder.Services.AddAuditModule();
builder.Services.AddMonitoringModule();

// ADR-024 §1: control-plane JWT auth. Signing key has one source — configuration
// "Jwt:SigningKey" (Base64, HMAC-SHA256, >= 32 bytes), checked by RequiredConfiguration above;
// no hardcoded fallback. issuer/audience intentionally unvalidated (single symmetric signer;
// see ADR-024 Rationale). NameClaimType/RoleClaimType align with api-spec.md §2.1 claims.
var jwtSigningKey = builder.Configuration["Jwt:SigningKey"]!;

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // MapInboundClaims defaults to true and would rename "sub"/"role" to XML-schema URIs,
        // breaking Actor.FromClaims and the RoleClaimType below — keep raw JWT claim names.
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(jwtSigningKey)),
            ValidateLifetime = true,
            ValidateIssuer = false,
            ValidateAudience = false,
            NameClaimType = "sub",
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemAuthorizationResultHandler>();

// 綁定失敗一律丟例外，由 UnhandledExceptionMiddleware 輸出 400 信封（預設只有 Development 會丟）。
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

// ADR-006: enum string wire format aligned with PascalCase enum members.
// allowIntegerValues=false rejects numeric enum values in request bodies.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter(allowIntegerValues: false));
});

var app = builder.Build();
app.Services.ValidateFailureStatusMaps();
app.UseTrustedProxies(RequiredConfiguration.KnownProxyNetworks(builder.Configuration));

// 接請求前把設定的 scope 寫進 registry；dotnet ef 停在 Build()，不會執行到這裡。
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<ScopeRegistrySync>().RunAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<UnhandledExceptionMiddleware>();

app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<RequestBodyLimitMiddleware>();

app.MapHealthEndpoints();

// ADR-033 §2: 所有端點都掛在帶租戶隔離的群組下，新端點預設受保護。
var api = app.MapTenantScopedGroup();
api.MapKeyLifecycleEndpoints();
api.MapAccessPolicyEndpoints();
api.MapTenantManagementEndpoints();
api.MapAuditEndpoints();
api.MapMonitoringEndpoints();

app.Run();

// Expose Program for WebApplicationFactory in test projects
public partial class Program;
