using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>The integration guide (docs/api/README.md) names only what the API documents have (ADR-060).</summary>
public sealed partial class OpenApiGuideTests
{
    // 指南中不是 operationId 的名稱：角色與事件。
    private static readonly string[] OtherNames =
        ["TenantAdmin", "KeyValidator", "KeyRevoked", "KeyGracePeriodExpired"];

    private static readonly string Folder = Path.Combine(OpenApiDocumentTests.RepositoryRoot(), "docs", "api");
    private static readonly string Guide = File.ReadAllText(Path.Combine(Folder, "README.md"));
    private static readonly JsonNode Document =
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, "integration.openapi.json")))!;

    private static readonly Dictionary<string, JsonNode> Operations = Document["paths"]!.AsObject()
        .SelectMany(path => path.Value!.AsObject())
        .ToDictionary(operation => operation.Value!["operationId"]!.GetValue<string>(), operation => operation.Value!);

    [Fact]
    public void EveryOperationTheGuideNames_IsInTheDocument()
    {
        var names = PascalCaseName().Matches(Guide).Select(m => m.Value).Distinct().ToList();

        names.Should().Contain("ValidateKey");
        names.Except(OtherNames).Should().BeSubsetOf(Operations.Keys);
    }

    [Fact]
    public void EveryExampleInTheGuide_FitsTheRequestSchema()
    {
        var check = new JsonSchemaCheck(Document);
        var examples = Example().Matches(Guide);

        // 每段 JSON 都要標明是哪個操作的範例，否則不會被檢查。
        examples.Should().NotBeEmpty().And.HaveCount(JsonBlock().Count(Guide));
        foreach (Match example in examples)
        {
            var operation = example.Groups["operation"].Value;
            var schema = check.Resolve(Operations[operation]["requestBody"]!)
                ["content"]!["application/json"]!["schema"]!;

            check.Differences(JsonNode.Parse(example.Groups["body"].Value), schema)
                .Should().BeEmpty("the {0} example must be a valid request", operation);
        }
    }

    [GeneratedRegex(@"\b(?:[A-Z][a-z]+){2,}\b")]
    private static partial Regex PascalCaseName();

    [GeneratedRegex(@"<!-- example: (?<operation>\w+) -->\s*```json\n(?<body>.*?)```", RegexOptions.Singleline)]
    private static partial Regex Example();

    [GeneratedRegex("^```json", RegexOptions.Multiline)]
    private static partial Regex JsonBlock();
}
