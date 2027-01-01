using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ApiKeyManagement.Api;
using ApiKeyManagement.Api.Auth;
using ApiKeyManagement.Api.Health;
using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.Api.OpenApi;
using ApiKeyManagement.AccessPolicy;
using ApiKeyManagement.Audit;
using ApiKeyManagement.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Observability;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.KeyLifecycle;
using ApiKeyManagement.Monitoring;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess;
using ApiKeyManagement.TenantManagement;
using Microsoft.AspNetCore.Authorization;

ContainerExit.OnUnhandledException();

var builder = WebApplication.CreateBuilder(args);

RequiredConfiguration.Validate(builder.Configuration, builder.Environment.IsDevelopment());

// 收集端逐行解析：非開發環境一筆一行 JSON、時間用 UTC，內容裡的換行只會是跳脫字元。
if (!builder.Environment.IsDevelopment())
{
    builder.Logging.AddJsonConsole(json =>
    {
        json.UseUtcTimestamp = true;
        json.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
        // 預設把中文與引號寫成 \uXXXX，值班時讀不懂。日誌不會嵌進 HTML；控制字元與換行仍會跳脫。
        json.JsonWriterOptions = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    });
}

builder.WebHost.ConfigureKestrel(kestrel => kestrel.ConfigureHttpsDefaults(TlsPolicy.Apply));
builder.Services.AddApiDocuments();
builder.Services.AddProblemDetails();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSharedWeb();
builder.Services.AddReadinessChecks();
// ADR-032 §3: each BC that consumes events passes its registration method here.
builder.Services.AddMessaging(builder.Configuration, AuditModule.AddAuditConsumers, MonitoringModule.AddMonitoringConsumers);
builder.Services.AddBackgroundJobs(builder.Configuration);
if (!builder.Environment.IsDevelopment())
    builder.Services.AddHostedService<AuditAccountCheckBackgroundService>();
builder.Services.AddMetricsExport(builder.Configuration);
builder.Services.AddTenantManagementModule();
builder.Services.AddTeamAccessModule();
builder.Services.AddKeyLifecycleModule();
builder.Services.AddAccessPolicyModule();
builder.Services.AddAuditModule();
builder.Services.AddMonitoringModule();

// ADR-024 §1 / ADR-036 §1: control-plane JWT auth; the mode was checked by RequiredConfiguration above.
builder.Services.AddControlPlaneAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddAuthorization();
builder.Services.AddOptions<ValidationLoadOptions>()
    .Bind(builder.Configuration.GetSection(ValidationLoadOptions.SectionName));
builder.Services.AddSingleton<ValidationLoadShedding>();
builder.Services.AddSingleton<ManagementRateLimitSettings>();
builder.Services.AddSingleton<ManagementRateLimiting>();
builder.Services.AddSingleton<RevokedTokenRejection>();
builder.Services.AddSingleton<AgentEndpointRestriction>();
builder.Services.AddSingleton(provider => new RefusedTokens(provider.GetRequiredService<TimeProvider>(), 10_000));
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
foreach (var warning in RequiredConfiguration.Warnings(builder.Configuration, app.Environment.IsDevelopment()))
    StartupLog.ConfigurationWarning(app.Logger, warning);
// 鍵名打錯時功能是關閉的，服務照常運作；這一筆讓人看得出來。
var humanClients = RequiredConfiguration.HumanClients(builder.Configuration).Count;
StartupLog.ClientLists(
    app.Logger, humanClients > 0 ? "on" : "off", humanClients,
    RequiredConfiguration.AgentClients(builder.Configuration).Count);
app.UseTrustedProxies(
    RequiredConfiguration.KnownProxyNetworks(builder.Configuration),
    RequiredConfiguration.ForwardLimit(builder.Configuration));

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

app.UseMiddleware<ValidationLoadShedding>();
app.UseSigningKeyGate();
app.UseAuthentication();
// 在授權之前：匿名與被拒絕的請求也要計數；在認證之後：才知道是誰。
if (RequiredConfiguration.ManagementRateLimitEnabled(builder.Configuration))
{
    // 第一次被取用時才建立計數器；先建立，指標從啟動就有 0 值。
    app.Services.GetRequiredService<ManagementRateLimiting>();
    app.UseMiddleware<ManagementRateLimiting>();
}

// 在限速之後、授權之前：被限速的請求不查資料庫，已登出的權杖一律 401 而不是 403。
app.UseMiddleware<RevokedTokenRejection>();
// 一律掛上：只要權杖被認出是 AI 就要受限，不另外看設定。
app.UseMiddleware<AgentEndpointRestriction>();
app.UseAuthorization();
app.UseMiddleware<RequestBodyLimitMiddleware>();

app.MapHealthEndpoints();

// ADR-033 §2: 所有端點都掛在帶租戶隔離的群組下，新端點預設受保護。
var api = app.MapTenantScopedGroup();
api.AddRateLimitClasses();
api.MapKeyLifecycleEndpoints();
api.MapAccessPolicyEndpoints();
api.MapTenantManagementEndpoints();
api.MapTeamAccessEndpoints();
api.MapAuditEndpoints();
api.MapMonitoringEndpoints();

app.Run();

// Expose Program for WebApplicationFactory in test projects
public partial class Program;
