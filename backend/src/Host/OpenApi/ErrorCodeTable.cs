using System.Text.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.SharedWeb;
using Microsoft.OpenApi;

namespace ApiKeyManagement.Api.OpenApi;

/// <summary>
/// The root <c>x-error-codes</c> of a document: what each code its operations list means. Operations
/// keep listing codes only.
/// </summary>
internal static class ErrorCodeTable
{
    public const string Extension = "x-error-codes";

    /// <summary>How <c>info.description</c> tells the reader to use the table.</summary>
    public const string Guidance =
        "每個錯誤碼的原因、下一步與能否重試，查本檔根層的 `x-error-codes`。`retry`："
        + "`never` 不要重試；`after-delay` 等 `Retry-After` 秒後用原請求重試；`reload-first` 重新讀取狀態後再試；"
        + "`fix-input` 修正輸入後再送；`re-sign` 重新簽章後再送；`new-token` 取得新的權杖後再送。";

    public static void Add(OpenApiDocument document, IEnumerable<ErrorGuide> guides)
    {
        var explanations = guides.SelectMany(g => g.Entries)
            .ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        var table = new JsonObject();
        // 沒有說明的碼不在這裡讓產生失敗：每個功能測試都會產生文件，由 OpenApiReferenceTests 指出缺哪一個。
        foreach (var code in Listed(document))
        {
            if (!explanations.TryGetValue(code, out var explanation))
                continue;

            table.Add(code, new JsonObject
            {
                ["retry"] = JsonNamingPolicy.KebabCaseLower.ConvertName(explanation.Retry.ToString()),
                ["cause"] = explanation.Cause,
                ["nextStep"] = explanation.NextStep,
            });
        }

        document.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
        document.Extensions[Extension] = new JsonNodeExtension(table);
    }

    private static SortedSet<string> Listed(OpenApiDocument document)
    {
        var codes = new SortedSet<string>(StringComparer.Ordinal);
        var schemas = document.Paths.Values
            .SelectMany(path => path.Operations!.Values)
            .SelectMany(operation => operation.Responses!.Values)
            .SelectMany(response => response.Content?.Values.AsEnumerable() ?? [])
            .Select(media => media.Schema!);
        foreach (var schema in schemas)
            Collect(schema, codes);

        return codes;
    }

    private static void Collect(IOpenApiSchema schema, SortedSet<string> codes)
    {
        if (schema.Properties?.TryGetValue("errorCode", out var errorCode) == true && errorCode.Enum is { } values)
        {
            foreach (var value in values)
                codes.Add(value.GetValue<string>());
        }

        foreach (var part in (schema.AllOf ?? []).Concat(schema.OneOf ?? []))
            Collect(part, codes);
    }
}
