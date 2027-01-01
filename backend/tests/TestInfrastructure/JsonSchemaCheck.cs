using System.Text.Json;
using System.Text.Json.Nodes;

namespace ApiKeyManagement.TestInfrastructure;

/// <summary>
/// Compares a JSON body with a schema of the API documents, covering the keywords those documents
/// use: <c>$ref</c>, <c>allOf</c>, <c>oneOf</c>, <c>type</c>, <c>enum</c>, <c>required</c>,
/// <c>properties</c>, <c>additionalProperties</c> and <c>items</c>. Unlike JSON Schema it also
/// refuses a field nobody declared: the published documents stay open to future fields, the tests
/// do not (ADR-060 §4).
/// </summary>
public sealed class JsonSchemaCheck(JsonNode document)
{
    /// <returns>One line per difference, each starting with the path of the field.</returns>
    public List<string> Differences(JsonNode? value, JsonNode schema, string path = "$")
    {
        var parts = new List<JsonObject>();
        Flatten(schema.AsObject(), parts);

        var choice = parts.Select(p => (p["oneOf"] ?? p["anyOf"]) as JsonArray).FirstOrDefault(c => c is not null);
        if (choice is not null)
            return Closest(value, choice, exactlyOne: parts.Any(p => p["oneOf"] is not null), path);

        var kind = value?.GetValueKind() ?? JsonValueKind.Null;
        var differences = new List<string>();
        foreach (var part in parts)
        {
            if (part["type"] is { } type && !Allows(type, value, kind))
                differences.Add($"{path}: is {Name(kind)}, the document says {type.ToJsonString()}");
            else if (part["enum"] is JsonArray values && !values.Any(v => JsonNode.DeepEquals(v, value)))
                differences.Add($"{path}: {value?.ToJsonString() ?? "null"} is not one of {values.ToJsonString()}");
        }

        if (differences.Count > 0)
            return differences;

        switch (value)
        {
            case JsonObject obj:
                CompareObject(obj, parts, path, differences);
                break;
            case JsonArray array when parts.Select(p => p["items"]).FirstOrDefault(i => i is not null) is { } items:
                for (var i = 0; i < array.Count; i++)
                    differences.AddRange(Differences(array[i], items, $"{path}[{i}]"));
                break;
        }

        return differences;
    }

    private void CompareObject(JsonObject value, List<JsonObject> parts, string path, List<string> differences)
    {
        foreach (var name in parts.SelectMany(p => p["required"]?.AsArray() ?? []))
        {
            if (!value.ContainsKey(name!.GetValue<string>()))
                differences.Add($"{path}.{name}: required, but missing");
        }

        // 沒有任何部分列出欄位：自由格式的物件。
        var described = parts.Any(p => p["properties"] is not null);
        var others = parts.Select(p => p["additionalProperties"]).FirstOrDefault(a => a is JsonObject);
        foreach (var (name, member) in value)
        {
            var schemas = parts.Select(p => p["properties"]?[name]).OfType<JsonNode>().ToList();
            if (schemas.Count == 0)
            {
                if (others is not null)
                    differences.AddRange(Differences(member, others, $"{path}.{name}"));
                else if (described)
                    differences.Add($"{path}.{name}: the document has no such field");
                continue;
            }

            var combined = schemas.Count == 1
                ? schemas[0]
                : new JsonObject { ["allOf"] = new JsonArray([.. schemas.Select(s => s.DeepClone())]) };
            differences.AddRange(Differences(member, combined, $"{path}.{name}"));
        }
    }

    private List<string> Closest(JsonNode? value, JsonArray choices, bool exactlyOne, string path)
    {
        List<string>? closest = null;
        var matches = 0;
        foreach (var choice in choices)
        {
            var differences = Differences(value, choice!, path);
            if (differences.Count == 0)
            {
                matches++;
                continue;
            }

            // {"type":"null"} 只用來表示可為 null，對非 null 的值沒有參考價值。
            if (choice!["type"]?.ToString() != "null" && (closest is null || differences.Count < closest.Count))
                closest = differences;
        }

        if (matches == 0)
            return closest ?? [$"{path}: matches none of the documented shapes"];

        return exactlyOne && matches > 1 ? [$"{path}: matches {matches} shapes of a oneOf"] : [];
    }

    /// <returns>What <paramref name="node"/> points to; the node itself when it is not a <c>$ref</c>.</returns>
    public JsonNode Resolve(JsonNode node)
    {
        if (node["$ref"] is not { } reference)
            return node;

        var target = document;
        foreach (var segment in reference.GetValue<string>()[2..].Split('/'))
            target = target[segment] ?? throw new InvalidOperationException($"Unresolved {reference}.");

        return target;
    }

    private void Flatten(JsonObject schema, List<JsonObject> parts)
    {
        parts.Add(schema);
        if (schema.ContainsKey("$ref"))
            Flatten(Resolve(schema).AsObject(), parts);

        foreach (var member in schema["allOf"]?.AsArray() ?? [])
            Flatten(member!.AsObject(), parts);
    }

    private static bool Allows(JsonNode type, JsonNode? value, JsonValueKind kind)
    {
        if (type is JsonArray types)
            return types.Any(t => Allows(t!, value, kind));

        return type.GetValue<string>() switch
        {
            "null" => kind == JsonValueKind.Null,
            "boolean" => kind is JsonValueKind.True or JsonValueKind.False,
            "string" => kind == JsonValueKind.String,
            "number" => kind == JsonValueKind.Number,
            "integer" => kind == JsonValueKind.Number && !value!.ToJsonString().Contains('.', StringComparison.Ordinal),
            "object" => kind == JsonValueKind.Object,
            "array" => kind == JsonValueKind.Array,
            var other => throw new InvalidOperationException($"Unknown schema type {other}."),
        };
    }

    private static string Name(JsonValueKind kind) => kind switch
    {
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => kind.ToString().ToLowerInvariant(),
    };
}
