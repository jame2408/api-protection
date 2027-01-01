using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;

namespace ApiKeyManagement.Api.OpenApi;

/// <summary>
/// Completes one operation: who may call it and every failure it can answer — the codes it declares
/// plus the ones the pipeline adds to an endpoint of its kind.
/// </summary>
internal static class OperationDescriptions
{
    private const string ProblemSchema = "Problem";
    private const string ProblemContentType = "application/problem+json";
    private const string JsonContentType = "application/json";
    private const string NulCharacterCode = "VALIDATION_ERROR:nul_character";

    public static async Task TransformAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancel)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var document = context.Document!;

        DescribeParameters(operation, metadata);
        SharePagingParameters(operation, document);
        DescribeCallers(operation, metadata, document);
        await DescribeVerdictsAsync(operation, context, cancel);
        await DescribeDownloadAsync(operation, context, cancel);
        DescribeFailures(operation, context);
        await DescribeFailureDetailsAsync(operation, context, cancel);
    }

    // 附加欄位與同一狀態的其他錯誤碼共用回應，所以列為選填。
    private static async Task DescribeFailureDetailsAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancel)
    {
        var registry = context.ApplicationServices.GetRequiredService<FailureStatusRegistry>();
        foreach (var details in context.Description.ActionDescriptor.EndpointMetadata.OfType<FailureDetailsMetadata>())
        {
            var status = ApiProblem.StatusOf(details.Code, registry)!.Status.ToString(CultureInfo.InvariantCulture);
            var body = await context.GetOrCreateSchemaAsync(details.BodyType, cancellationToken: cancel);
            var schema = operation.Responses![status].Content![ProblemContentType].Schema!;
            var members = schema.AllOf![1].Properties!;
            foreach (var (name, member) in body.Properties!)
                members.Add(name, member);
        }
    }

    // 查詢參數的 [Description]、[AllowedValues] 寫在端點的參數上。
    private static void DescribeParameters(OpenApiOperation operation, IList<object> metadata)
    {
        var declared = metadata.OfType<MethodInfo>().FirstOrDefault()?.GetParameters() ?? [];
        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
        {
            var source = declared.FirstOrDefault(p => p.Name == parameter.Name);
            if (source?.GetCustomAttribute<DescriptionAttribute>() is { } description)
                parameter.Description = description.Description;
            if (source?.GetCustomAttribute<AllowedValuesAttribute>() is { } allowed
                && parameter.Schema is OpenApiSchema schema)
            {
                ApiDocuments.SetEnum(schema, allowed);
            }
        }
    }

    // 分頁參數每個集合查詢都一樣，只定義一次。
    private static void SharePagingParameters(OpenApiOperation operation, OpenApiDocument document)
    {
        for (var i = 0; i < operation.Parameters?.Count; i++)
        {
            if (operation.Parameters[i] is not OpenApiParameter { In: ParameterLocation.Query } parameter)
                continue;

            var name = parameter.Description switch
            {
                PagingParameterDescriptions.PageSize => "PageSize",
                PagingParameterDescriptions.Cursor => "Cursor",
                _ => null,
            };
            if (name is null)
                continue;

            if (document.Components?.Parameters?.ContainsKey(name) != true)
                document.AddComponent<IOpenApiParameter>(name, parameter);
            operation.Parameters[i] = new OpenApiParameterReference(name, document);
        }
    }

    private static void DescribeCallers(
        OpenApiOperation operation, IList<object> metadata, OpenApiDocument document)
    {
        if (IsAnonymous(metadata))
            return;

        operation.Security =
        [
            new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(ApiDocuments.SecuritySchemeName, document)] = [],
            },
        ];

        var roles = ApiDocuments.RolesOf(metadata)
            .Select(role => role == MachineRoles.LegacySystem ? $"{role}（過渡期的舊系統帳號角色）" : role);
        var agents = metadata.OfType<AllowsAgentsMetadata>().Any() ? "可呼叫" : "不可呼叫";
        var allowed = $"可用角色：{string.Join("、", roles)}。\n\nAI 代理人：{agents}。";
        operation.Description = string.IsNullOrEmpty(operation.Description)
            ? allowed
            : $"{operation.Description}\n\n{allowed}";
    }

    private static bool IsAnonymous(IList<object> metadata) => metadata.OfType<IAllowAnonymous>().Any();

    // 匯出完成後的 200 是檔案；JSON 檔與狀態本文同一個 content type。
    private static async Task DescribeDownloadAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancel)
    {
        var download = context.Description.ActionDescriptor.EndpointMetadata
            .OfType<DownloadMetadata>().LastOrDefault();
        if (download is null)
            return;

        var content = ((OpenApiResponse)operation.Responses!["200"]).Content!;
        var json = content[JsonContentType];
        var document = context.Document!;
        var name = download.JsonItemType.Name;
        document.AddComponent(
            name, await context.GetOrCreateSchemaAsync(download.JsonItemType, cancellationToken: cancel));
        var file = new OpenApiSchema
        {
            Type = JsonSchemaType.Array,
            Items = new OpenApiSchemaReference(name, document),
        };
        json.Schema = new OpenApiSchema { OneOf = [json.Schema!, file] };
        foreach (var contentType in download.OtherContentTypes)
            content.Add(contentType, new() { Schema = new OpenApiSchema { Type = JsonSchemaType.String } });
    }

    // validate-key 的拒絕也是 200：成功與拒絕兩種本文。
    private static async Task DescribeVerdictsAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancel)
    {
        var verdicts = context.Description.ActionDescriptor.EndpointMetadata
            .OfType<VerdictFailuresMetadata>().LastOrDefault();
        if (verdicts is null)
            return;

        var document = context.Document!;
        var name = verdicts.BodyType.Name;
        document.AddComponent(
            name, await context.GetOrCreateSchemaAsync(verdicts.BodyType, cancellationToken: cancel));

        var hints = verdicts.HttpStatusHints.OrderBy(h => h.Key, StringComparer.Ordinal).ToList();
        var refused = new OpenApiSchema
        {
            AllOf =
            [
                new OpenApiSchemaReference(name, document),
                new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                    {
                        ["errorCode"] = Strings(hints.Select(h => h.Key)),
                        ["httpStatusHint"] = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Integer,
                            Enum = hints.Select(h => h.Value).Distinct().Order()
                                .Select(v => (JsonNode)JsonValue.Create(v)).ToList(),
                        },
                    },
                },
            ],
        };

        var response = (OpenApiResponse)operation.Responses!["200"];
        var media = response.Content![JsonContentType];
        media.Schema = new OpenApiSchema { OneOf = [media.Schema!, refused] };
        response.Description = "判定結果：`valid` 為 `true` 表示通過；`false` 表示拒絕，"
            + "Gateway 依 `httpStatusHint` 回應它的呼叫端。\n\n| errorCode | httpStatusHint |\n|:--|:--|\n"
            + string.Join('\n', hints.Select(h => string.Create(
                CultureInfo.InvariantCulture, $"| {h.Key} | {h.Value} |")));
    }

    private static void DescribeFailures(OpenApiOperation operation, OpenApiOperationTransformerContext context)
    {
        var registry = context.ApplicationServices.GetRequiredService<FailureStatusRegistry>();
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var shared = SharedCodes(context).ToHashSet(StringComparer.Ordinal);
        // 帶附加欄位的回應是該端點自己的，即使錯誤碼是共通的。
        var detailed = metadata.OfType<FailureDetailsMetadata>().Select(d => d.Code).ToList();
        var codes = shared
            .Concat(metadata.OfType<FailureCodesMetadata>().SelectMany(m => m.Codes))
            .Distinct(StringComparer.Ordinal)
            .Select(code => (
                Code: code,
                Status: ApiProblem.StatusOf(code, registry)?.Status ?? throw new InvalidOperationException(
                    $"{context.Description.RelativePath}: failure code '{code}' has no HTTP status in "
                    + "FailureStatusRegistry.")));

        var document = context.Document!;
        AddProblemSchema(document);
        foreach (var status in codes.GroupBy(c => c.Status).OrderBy(g => g.Key))
        {
            var names = status.Select(c => c.Code).Order(StringComparer.Ordinal).ToList();
            operation.Responses![status.Key.ToString(CultureInfo.InvariantCulture)] =
                names.All(shared.Contains) && !names.Intersect(detailed).Any()
                    ? SharedFailure(document, status.Key, names)
                    : Failure(document, status.Key, names);
        }

        var responses = new OpenApiResponses();
        foreach (var (status, response) in operation.Responses!.OrderBy(r => r.Key, StringComparer.Ordinal))
            responses.Add(status, response);
        operation.Responses = responses;
    }

    // 全是管線共通錯誤的回應各端點相同：定義一次，端點引用。
    private static OpenApiResponseReference SharedFailure(
        OpenApiDocument document, int status, List<string> codes)
    {
        var name = SharedResponseName(codes);
        if (document.Components?.Responses?.ContainsKey(name) != true)
        {
            var response = Failure(document, status, codes);
            // 回這兩種狀態的每一處都送 Retry-After：限速、驗證端點減載、簽章金鑰未載入、資料庫暫時性錯誤。
            if (status is StatusCodes.Status429TooManyRequests or StatusCodes.Status503ServiceUnavailable)
            {
                response.Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
                {
                    [HeaderNames.RetryAfter] = new OpenApiHeader
                    {
                        Description = "再次嘗試前要等的秒數",
                        Required = true,
                        Schema = new OpenApiSchema { Type = JsonSchemaType.Integer },
                    },
                };
            }

            document.AddComponent<IOpenApiResponse>(name, response);
        }

        return new OpenApiResponseReference(name, document);
    }

    // 名稱只由錯誤碼決定；出現新的組合時產生失敗，要在這裡命名。
    private static string SharedResponseName(List<string> codes) => string.Join(',', codes) switch
    {
        $"{HostMiddlewareFailureCodes.ValidationError},{NulCharacterCode}" => "BadRequest",
        $"{ApiProblem.TokenRevokedCode},{ApiProblem.UnauthorizedCode}" => "Unauthorized",
        $"{ApiProblem.AgentNotAllowedCode},{ApiProblem.ForbiddenCode}" => "Forbidden",
        HostMiddlewareFailureCodes.Conflict => "Conflict",
        ApiProblem.PayloadTooLargeCode => "PayloadTooLarge",
        ApiProblem.RateLimitedCode => "TooManyRequests",
        ApiProblem.InternalErrorCode => "InternalError",
        ApiProblem.ServiceUnavailableCode => "ServiceUnavailable",
        var other => throw new InvalidOperationException($"Name the shared failure response of '{other}'."),
    };

    private static OpenApiResponse Failure(OpenApiDocument document, int status, List<string> codes) => new()
    {
        Description = Meaning(status),
        Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
        {
            [ProblemContentType] = new()
            {
                Schema = new OpenApiSchema
                {
                    AllOf =
                    [
                        new OpenApiSchemaReference(ProblemSchema, document),
                        new OpenApiSchema
                        {
                            Type = JsonSchemaType.Object,
                            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                            {
                                ["errorCode"] = Strings(codes),
                            },
                        },
                    ],
                },
            },
        },
    };

    // 錯誤碼列在 enum，說明只講狀態的意思。
    private static string Meaning(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "輸入不合規則",
        StatusCodes.Status401Unauthorized => "未通過認證",
        StatusCodes.Status403Forbidden => "不允許此操作",
        StatusCodes.Status404NotFound => "找不到",
        StatusCodes.Status409Conflict => "與目前狀態衝突",
        StatusCodes.Status413PayloadTooLarge => "request body 太大",
        StatusCodes.Status422UnprocessableEntity => "無法照此內容處理",
        StatusCodes.Status429TooManyRequests => "超過限速",
        StatusCodes.Status500InternalServerError => "伺服器錯誤",
        StatusCodes.Status503ServiceUnavailable => "暫時無法服務",
        _ => throw new InvalidOperationException($"Describe what status {status} means."),
    };

    /// <summary>What the pipeline answers on behalf of an endpoint, according to what the endpoint is.</summary>
    private static IEnumerable<string> SharedCodes(OpenApiOperationTransformerContext context)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var writes = !HttpMethods.IsGet(context.Description.HttpMethod!);

        // UnhandledExceptionMiddleware、資料庫暫時性錯誤。
        yield return ApiProblem.InternalErrorCode;
        yield return ApiProblem.ServiceUnavailableCode;

        // 參數或本文解析失敗、U+0000。沒有任何輸入的端點不會發生。
        if (context.Description.ParameterDescriptions.Count > 0)
        {
            yield return HostMiddlewareFailureCodes.ValidationError;
            yield return NulCharacterCode;
        }

        if (writes)
        {
            yield return ApiProblem.PayloadTooLargeCode;
            // 並行寫入衝突；validate-key 是查詢，沒有這種衝突。
            if (context.Description.RelativePath != ValidateKeyEndpoint.Route.TrimStart('/'))
                yield return HostMiddlewareFailureCodes.Conflict;
        }

        if (metadata.OfType<RateLimitMetadata>().LastOrDefault()?.Class != RateLimitClass.Exempt)
            yield return ApiProblem.RateLimitedCode;

        if (IsAnonymous(metadata))
            yield break;

        var roles = ApiDocuments.RolesOf(metadata);
        yield return ApiProblem.UnauthorizedCode;
        // 兼帶系統角色的人員權杖在系統帳號端點上也會查是否已登出（RevokedTokenRejection）。
        yield return ApiProblem.TokenRevokedCode;
        if (roles.Count > 0)
        {
            yield return ApiProblem.ForbiddenCode;
            // 開放的端點也會回：AI 代表的角色不是 TenantAdmin、Consumer。
            yield return ApiProblem.AgentNotAllowedCode;
        }
    }

    private static OpenApiSchema Strings(IEnumerable<string> values) => new()
    {
        Type = JsonSchemaType.String,
        Enum = values.Select(v => (JsonNode)JsonValue.Create(v)).ToList(),
    };

    private static void AddProblemSchema(OpenApiDocument document)
    {
        if (document.Components?.Schemas?.ContainsKey(ProblemSchema) == true)
            return;

        static OpenApiSchema Text(string description)
            => new() { Type = JsonSchemaType.String, Description = description };

        document.AddComponent(ProblemSchema, new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Description = "RFC 9457 Problem Details。部分錯誤另帶處理所需的欄位，見各端點。",
            Required = new HashSet<string>(StringComparer.Ordinal)
            {
                "type", "title", "status", "errorCode", "traceId",
            },
            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
            {
                ["type"] = Text("錯誤類型的 URI，由 errorCode 轉成"),
                ["title"] = Text("給人看的簡短標題"),
                ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Description = "HTTP 狀態碼" },
                ["errorCode"] = Text("穩定的錯誤碼，程式用它判斷原因"),
                ["traceId"] = Text("對應伺服器日誌的識別碼"),
            },
        });
    }
}
