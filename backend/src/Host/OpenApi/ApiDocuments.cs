using System.Collections.Concurrent;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ApiKeyManagement.Api.OpenApi;

/// <summary>
/// The two API documents of ADR-060: one for the teams and systems that integrate, one for platform
/// and security administrators. Which one an endpoint is in follows from its roles.
/// </summary>
public static class ApiDocuments
{
    public const string Integration = "integration";
    public const string Admin = "admin";

    public const string SecuritySchemeName = "Bearer";

    private const string Version = "1.0.0";

    private static readonly string[] IntegratorRoles =
        ["TenantAdmin", "Consumer", .. MachineRoles.All];

    public static IServiceCollection AddApiDocuments(this IServiceCollection services)
    {
        foreach (var name in new[] { Integration, Admin })
        {
            var schemaNames = new ConcurrentDictionary<string, Type>(StringComparer.Ordinal);
            services.AddOpenApi(name, options =>
            {
                options.ShouldInclude = description => AudienceOf(description) == name;
                options.CreateSchemaReferenceId = type => SchemaName(type, schemaNames);
                options.AddSchemaTransformer(DescribeSchema);
                options.AddOperationTransformer(OperationDescriptions.TransformAsync);
                options.AddDocumentTransformer((document, context, _) =>
                {
                    Describe(document, name);
                    AllowNullInFreeFormMembers(document);
                    ErrorCodeTable.Add(document, context.ApplicationServices.GetServices<ErrorGuide>());
                    Examples.Add(document);
                    return Task.CompletedTask;
                });
            });
        }

        return services;
    }

    public static IReadOnlyList<string> RolesOf(IEnumerable<object> metadata)
        => metadata.OfType<AuthorizationPolicy>()
            .SelectMany(policy => policy.Requirements.OfType<RolesAuthorizationRequirement>())
            .SelectMany(requirement => requirement.AllowedRoles)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <returns>The document the endpoint belongs to; null for endpoints that are not part of the API.</returns>
    private static string? AudienceOf(ApiDescription description)
    {
        var path = description.RelativePath ?? string.Empty;
        if (!path.StartsWith("api/", StringComparison.Ordinal)
            && !path.StartsWith("internal/", StringComparison.Ordinal))
        {
            return null;
        }

        // 管理介面的登入紀錄端點租戶角色也能呼叫，但使用方不需要（ADR-060 §1）。
        if (path.StartsWith("api/v1/console/", StringComparison.Ordinal))
            return Admin;

        return RolesOf(description.ActionDescriptor.EndpointMetadata).Intersect(IntegratorRoles).Any()
            ? Integration
            : Admin;
    }

    // 只用型別名稱時，各端點的巢狀 Request 會指向同一個結構。
    private static string? SchemaName(JsonTypeInfo type, ConcurrentDictionary<string, Type> names)
    {
        var name = OpenApiOptions.CreateDefaultSchemaReferenceId(type);
        if (name is null)
            return null;

        var target = Nullable.GetUnderlyingType(type.Type) ?? type.Type;
        if (target.DeclaringType is { } owner)
            name = WithoutSuffix(WithoutSuffix(owner.Name, "Endpoints"), "Endpoint") + name;

        var first = names.GetOrAdd(name, target);

        return first == target
            ? name
            : throw new InvalidOperationException(
                $"Schema name '{name}' is used by both {first.FullName} and {target.FullName}; rename one of them.");
    }

    private static string WithoutSuffix(string name, string suffix)
        => name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : name;

    private static Task DescribeSchema(
        OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancel)
    {
        // 解析端接受字串型的數字，回應一律寫數字；文件只說數字。
        if (schema.Type is { } type && type.HasFlag(JsonSchemaType.String)
            && (type.HasFlag(JsonSchemaType.Integer) || type.HasFlag(JsonSchemaType.Number)))
        {
            schema.Type = type & ~JsonSchemaType.String;
            schema.Pattern = null;
        }

        if (context.JsonTypeInfo.Kind == JsonTypeInfoKind.Object && schema.Properties is { Count: > 0 })
        {
            var isRequest = context.ParameterDescription?.Source == BindingSource.Body;
            schema.Required = context.JsonTypeInfo.Properties
                .Where(p => isRequest ? MustBeSent(p, schema) : IsAlwaysWritten(p))
                .Select(p => p.Name)
                .ToHashSet(StringComparer.Ordinal);
        }

        // [AllowedValues] 只用來寫進文件；本系統沒有啟用屬性驗證，值仍由 Handler 檢查。
        if (Attribute<AllowedValuesAttribute>(context.JsonPropertyInfo) is { } allowed)
            SetEnum(schema, allowed);

        return Task.CompletedTask;
    }

    // 可為 null 的欄位省略和送 null 一樣；另有 [Required] 者除外。
    private static bool MustBeSent(JsonPropertyInfo property, OpenApiSchema schema)
        => Attribute<RequiredAttribute>(property) is not null
           || (!property.IsSetNullable && schema.Required?.Contains(property.Name) == true);

    private static bool IsAlwaysWritten(JsonPropertyInfo property)
        => Attribute<JsonIgnoreAttribute>(property) is null;

    private static T? Attribute<T>(JsonPropertyInfo? property)
        where T : Attribute
        => property?.AttributeProvider?.GetCustomAttributes(typeof(T), inherit: true).OfType<T>().FirstOrDefault();

    internal static void SetEnum(OpenApiSchema schema, AllowedValuesAttribute allowed)
    {
        var values = allowed.Values.Select(v => (JsonNode)JsonValue.Create((string)v!)).ToList();
        // enum 與 type 是各自獨立的限制：可為 null 的欄位不列 null，null 就不合法。
        if (schema.Type?.HasFlag(JsonSchemaType.Null) == true)
            values.Add(JsonNullSentinel.JsonNull);
        schema.Enum = values;
    }

    // 產生器把可為 null 的 JsonElement 寫成 oneOf[null, 任意]；任意已含 null，兩支同時符合就不成立。
    private static void AllowNullInFreeFormMembers(OpenApiDocument document)
    {
        foreach (var schema in document.Components!.Schemas!.Values)
        {
            foreach (var (name, member) in schema.Properties?.ToList() ?? [])
            {
                if (member.OneOf?.OfType<OpenApiSchemaReference>()
                        .FirstOrDefault(r => r.Reference.Id == nameof(JsonElement)) is { } anything)
                {
                    schema.Properties![name] = anything;
                }
            }
        }
    }

    private static void Describe(OpenApiDocument document, string name)
    {
        document.Info = new OpenApiInfo
        {
            Title = name == Integration ? "API 金鑰管理系統：串接 API" : "API 金鑰管理系統：平台管理 API",
            Version = Version,
            Description = Introduction(name),
        };
        // 部署位址因環境而異，不寫進文件。
        document.Servers = [new OpenApiServer { Url = "/", Description = "路徑相對於部署位址的根目錄" }];

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal)
        {
            [SecuritySchemeName] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "身分提供者簽發的存取權杖。每個端點允許的角色寫在該端點的說明。",
            },
        };

        Sort(document);
    }

    // 端點註冊順序與結構產生順序不是契約；排序後檔案的差異只來自 API 本身。
    private static void Sort(OpenApiDocument document)
    {
        var paths = new OpenApiPaths();
        foreach (var (path, item) in document.Paths.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var operations = (OpenApiPathItem)item;
            operations.Operations = operations.Operations!
                .OrderBy(o => o.Key.Method, StringComparer.Ordinal)
                .ToDictionary(o => o.Key, o => o.Value);
            paths.Add(path, operations);
        }

        document.Paths = paths;
        var components = document.Components!;
        components.Schemas = ByName(components.Schemas);
        components.Responses = ByName(components.Responses);
        components.Parameters = ByName(components.Parameters);
        document.Tags = document.Tags?.OrderBy(t => t.Name, StringComparer.Ordinal).ToHashSet();
    }

    private static Dictionary<string, T>? ByName<T>(IDictionary<string, T>? components)
        => components?.OrderBy(c => c.Key, StringComparer.Ordinal)
            .ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);

    private static string Introduction(string name)
    {
        var integration = name == Integration;

        return string.Join('\n',
            integration
                ? "給使用 API 的團隊（租戶管理員、Consumer），以及系統帳號：Gateway、洩漏掃描與偵測工具。"
                : "給平台管理員與資安管理員：租戶、平台設定、偵測規則、安全事件與告警。",
            string.Empty,
            "## 認證",
            string.Empty,
            "所有端點都要帶 `Authorization: Bearer <JWT>`。"
            + (integration
                ? "系統帳號的權杖只能呼叫它自己的那一個端點。"
                    + "路徑含 `{tenantId}` 時，租戶角色只能存取自己的租戶；Consumer 只能存取自己的金鑰。"
                : "每個端點允許的角色寫在該端點的說明。")
            + "AI 代理人代表使用者呼叫時（ADR-062），只能使用說明標示「AI 代理人：可呼叫」的端點。",
            string.Empty,
            "## 錯誤格式",
            string.Empty,
            "失敗回應是 RFC 9457 Problem Details（`application/problem+json`）。"
            + "程式請用 `errorCode` 判斷原因，回報問題時附上 `traceId`。"
            + ErrorCodeTable.Guidance
            + (integration ? "\n例外：`validate-key` 的判定結果一律是 HTTP 200，見該端點。" : string.Empty),
            string.Empty,
            "## 分頁",
            string.Empty,
            "集合查詢用游標分頁：`pageSize` 預設 20、上限 100；下一頁把 `pagination.nextCursor` 放進 `cursor`，"
            + "`nextCursor` 為 `null` 表示最後一頁。",
            string.Empty,
            "## 其他",
            string.Empty,
            "- 欄位名稱用 camelCase，時間用 ISO 8601。",
            "- request body 上限 1 MiB，任何輸入都不得含 U+0000。",
            "- 429 與 503 附 `Retry-After`（秒）。",
            "- 可帶 `X-Correlation-Id`（UUID），回應會帶回。");
    }
}
