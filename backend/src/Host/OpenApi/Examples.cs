using System.Text.Json.Nodes;
using Microsoft.OpenApi;

namespace ApiKeyManagement.Api.OpenApi;

/// <summary>
/// Gives every JSON request body and JSON success response an example, composed from its schema and
/// <see cref="ExampleValues"/>; <c>Problem</c> has the one example all failures share.
/// </summary>
internal static class Examples
{
    private const string JsonContentType = "application/json";
    // validate-key 有兩種憑證與兩種判定，各給一個。
    private const string ValidateKeyOperation = "ValidateKey";
    // 建立金鑰另附 Bearer 的寫法；ExampleValues 以這個名稱覆寫。
    private const string CreateKeyOperation = "CreateApiKey";

    public static void Add(OpenApiDocument document)
    {
        foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations!.Values))
        {
            var id = operation.OperationId!;
            if (operation.RequestBody?.Content?.TryGetValue(JsonContentType, out var request) == true)
                AddToRequest(id, request);

            var successes = operation.Responses!
                .Where(r => r.Key.StartsWith('2'))
                .SelectMany(r => r.Value.Content?.Where(c => c.Key == JsonContentType) ?? []);
            foreach (var (_, response) in successes)
                AddToResponse(id, response);
        }

        var problem = (OpenApiSchema)document.Components!.Schemas!["Problem"];
        problem.Examples = [Compose("", "Problem", problem, isRequest: false)!];
    }

    private static void AddToRequest(string operation, OpenApiMediaType media)
    {
        if (operation == CreateKeyOperation)
        {
            media.Examples = BothCredentialTypes(media.Schema!, isRequest: true);
            return;
        }

        if (operation != ValidateKeyOperation)
        {
            media.Example = Compose(operation, null, media.Schema!, isRequest: true);
            return;
        }

        media.Examples = Named(
            ("signature", "簽章請求（建議）", Without("apiKey")),
            ("bearer", "Bearer 金鑰", Without("signature")));

        JsonNode Without(string credential)
        {
            var body = Compose(operation, null, media.Schema!, isRequest: true)!.AsObject();
            if (credential == "signature")
                body.Remove(credential);
            else
            {
                body.Remove(credential);
                body["signature"] = Compose(operation, null, SignatureOf(media.Schema!), isRequest: true);
            }

            return body;
        }
    }

    private static void AddToResponse(string operation, OpenApiMediaType media)
    {
        if (operation == CreateKeyOperation)
        {
            media.Examples = BothCredentialTypes(media.Schema!, isRequest: false);
            return;
        }

        if (operation != ValidateKeyOperation)
        {
            media.Example = Compose(operation, null, media.Schema!, isRequest: false);
            return;
        }

        var verdicts = media.Schema!.OneOf!;
        media.Examples = Named(
            ("valid", "通過（簽章請求）", Compose(operation, null, verdicts[0], isRequest: false)!),
            // 拒絕的本文是 allOf：第一項是結構，第二項只限縮列舉值。
            ("refused", "拒絕", Compose(operation, null, verdicts[1].AllOf![0], isRequest: false)!));
    }

    private static Dictionary<string, IOpenApiExample> BothCredentialTypes(IOpenApiSchema schema, bool isRequest)
        => Named(
            ("signature", "簽章金鑰（建議）", Compose(CreateKeyOperation, null, schema, isRequest)!),
            ("bearer", "Bearer 金鑰", Compose($"{CreateKeyOperation}:bearer", null, schema, isRequest)!));

    private static IOpenApiSchema SignatureOf(IOpenApiSchema request)
        => NotNull(request.Properties!["signature"]);

    private static Dictionary<string, IOpenApiExample> Named(
        params (string Name, string Summary, JsonNode Value)[] examples)
        => examples.ToDictionary(
            e => e.Name,
            e => (IOpenApiExample)new OpenApiExample { Summary = e.Summary, Value = e.Value },
            StringComparer.Ordinal);

    private static IOpenApiSchema NotNull(IOpenApiSchema schema)
        => (schema.OneOf ?? schema.AnyOf)?.First(s => s.Type != JsonSchemaType.Null) ?? schema;

    // 表裡沒有、也無從由結構決定的欄位得到 null；不可為 null 的欄位會讓範例測試失敗。
    private static JsonNode? Compose(string operation, string? owner, IOpenApiSchema schema, bool isRequest)
    {
        schema = NotNull(schema);
        if (schema is OpenApiSchemaReference reference)
            owner = reference.Reference.Id;

        if (schema.Properties is { Count: > 0 } properties)
        {
            var body = new JsonObject();
            foreach (var (name, property) in properties)
            {
                var value = ExampleValues.TryFind(operation, owner, name, out var known)
                    ? known?.DeepClone()
                    : Compose(operation, null, property, isRequest);
                // 沒有值時：請求省略；回應只有必有的欄位才寫 null，其餘實際上也會省略（例如簽章金鑰的 rawKey）。
                if (value is not null || (!isRequest && schema.Required?.Contains(name) == true))
                    body.Add(name, value);
            }

            return body;
        }

        if (schema.Items is { } items)
            return new JsonArray(Compose(operation, null, items, isRequest));

        if (schema.Enum is { Count: > 0 } values)
            return values[0].DeepClone();

        return schema.Type?.HasFlag(JsonSchemaType.Boolean) == true ? JsonValue.Create(true) : null;
    }
}
