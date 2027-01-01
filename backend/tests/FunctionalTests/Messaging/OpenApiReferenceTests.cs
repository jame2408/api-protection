using System.Text.Json.Nodes;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>The API documents explain every code they list and show an example of every body.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OpenApiReferenceTests(MessagingFixture fixture)
{
    private const string Json = "application/json";

    private static readonly string[] DocumentNames = ["integration", "admin"];
    private static readonly string[] RetryAdvices =
        ["never", "after-delay", "reload-first", "fix-input", "re-sign", "new-token"];

    [Fact]
    public async Task EveryListedErrorCode_IsExplained_AndNothingElseIs()
    {
        var listedAnywhere = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in DocumentNames)
        {
            var document = await GenerateAsync(name);
            var listed = new HashSet<string>(StringComparer.Ordinal);
            CollectErrorCodes(document, listed);
            var table = document["x-error-codes"]!.AsObject();

            table.Select(e => e.Key).Should().BeEquivalentTo(listed, "x-error-codes of {0}", name);
            foreach (var (code, entry) in table)
            {
                RetryAdvices.Should().Contain(entry!["retry"]!.GetValue<string>(), code);
                entry["cause"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace(code);
                entry["nextStep"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace(code);
            }

            listedAnywhere.UnionWith(listed);
        }

        fixture.Factory.Services.GetServices<ErrorGuide>().SelectMany(g => g.Entries.Keys)
            .Except(listedAnywhere)
            .Should().BeEmpty("an explanation of a code no document lists is stale");
    }

    [Theory]
    [InlineData("integration")]
    [InlineData("admin")]
    public async Task EveryJsonBody_HasAnExampleThatFitsItsSchema(string name)
    {
        var document = await GenerateAsync(name);
        var check = new JsonSchemaCheck(document);
        var failures = new List<string>();

        void Verify(string where, JsonNode media)
        {
            var examples = media["examples"]?.AsObject().Select(e => e.Value!["value"]).ToList()
                           ?? [media["example"]];
            foreach (var example in examples)
            {
                if (example is null)
                    failures.Add($"{where}: no example");
                else
                    failures.AddRange(check.Differences(example, media["schema"]!).Select(d => $"{where}: {d}"));
            }
        }

        foreach (var (path, item) in document["paths"]!.AsObject())
        {
            foreach (var (method, operation) in item!.AsObject())
            {
                var where = $"{method.ToUpperInvariant()} {path}";
                if (operation!["requestBody"]?["content"]?[Json] is { } request)
                    Verify($"{where} request", request);

                foreach (var (status, response) in operation["responses"]!.AsObject())
                {
                    if (status.StartsWith('2') && check.Resolve(response!)["content"]?[Json] is { } success)
                        Verify($"{where} {status}", success);
                }
            }
        }

        var problem = document["components"]!["schemas"]!["Problem"]!;
        var shared = problem["examples"]?.AsArray();
        shared.Should().NotBeNullOrEmpty();
        failures.AddRange(check.Differences(shared![0], problem).Select(d => $"Problem: {d}"));

        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task ValidateKey_ShowsBothCredentialsAndBothVerdicts()
    {
        var operation = (await GenerateAsync("integration"))
            ["paths"]!["/api/internal/v1/validate-key"]!["post"]!;

        var requests = Values(operation["requestBody"]!["content"]![Json]!);
        requests.Should().ContainSingle(r => r["apiKey"] != null && r["signature"] == null);
        requests.Should().ContainSingle(r => r["apiKey"] == null && r["signature"] != null);

        Values(operation["responses"]!["200"]!["content"]![Json]!)
            .Select(r => r["valid"]!.GetValue<bool>())
            .Should().BeEquivalentTo([true, false]);

        static List<JsonNode> Values(JsonNode media)
            => media["examples"]!.AsObject().Select(e => e.Value!["value"]!).ToList();
    }

    // 嚴格的驗證器把 enum 與 type 分開判定，oneOf 只能符合一支；範例與回應的 null 要兩者都過得了。
    [Theory]
    [InlineData("integration")]
    [InlineData("admin")]
    public async Task ANullableMember_ReallyAcceptsNull(string name)
    {
        var document = await GenerateAsync(name);
        var check = new JsonSchemaCheck(document);
        var refusing = new List<string>();

        void Visit(JsonNode? node, string path)
        {
            if (node is JsonArray array)
            {
                for (var i = 0; i < array.Count; i++)
                    Visit(array[i], $"{path}/{i}");
            }

            if (node is not JsonObject schema)
                return;

            var nullable = schema["type"] is JsonArray types && types.Any(t => t!.GetValue<string>() == "null")
                           || schema["oneOf"] is JsonArray choices
                           && choices.Any(c => c!["type"]?.ToString() == "null");
            if (nullable && check.Differences(null, schema).Count > 0)
                refusing.Add(path);

            foreach (var (key, child) in schema)
            {
                if (key is not ("example" or "examples" or "x-error-codes"))
                    Visit(child, $"{path}/{key}");
            }
        }

        Visit(document, "#");

        refusing.Should().BeEmpty();
    }

    private static void CollectErrorCodes(JsonNode? node, HashSet<string> codes)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["properties"]?["errorCode"]?["enum"] is JsonArray values)
                    codes.UnionWith(values.Select(v => v!.GetValue<string>()));
                foreach (var (_, child) in obj)
                    CollectErrorCodes(child, codes);
                break;
            case JsonArray array:
                foreach (var child in array)
                    CollectErrorCodes(child, codes);
                break;
        }
    }

    private async Task<JsonNode> GenerateAsync(string name)
    {
        var document = await fixture.Factory.Services
            .GetRequiredKeyedService<IOpenApiDocumentProvider>(name)
            .GetOpenApiDocumentAsync();

        return JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1))!;
    }
}
