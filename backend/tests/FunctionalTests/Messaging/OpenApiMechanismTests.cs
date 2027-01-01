using System.Text.Json.Nodes;
using ApiKeyManagement.Api.OpenApi;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>What keeps the API documents honest refuses what it should (ADR-060).</summary>
public sealed class OpenApiMechanismTests
{
    private const string Document = """
        {"components":{"schemas":{
          "Key":{"type":"object","required":["id","status"],"properties":{
            "id":{"type":"string"},"status":{"enum":["Active","Revoked"]},"note":{"type":["null","string"]}}}}},
         "schema":{"type":"object","required":["data"],"properties":{
           "data":{"type":"array","items":{"$ref":"#/components/schemas/Key"}}}}}
        """;

    [Theory]
    [InlineData("""{"data":[{"id":"1","status":"Active","note":null}]}""", null)]
    [InlineData("""{"data":[{"id":"1","status":"Active","rawKey":"x"}]}""", "$.data[0].rawKey: the document has no such field")]
    [InlineData("""{"data":[{"id":"1"}]}""", "$.data[0].status: required, but missing")]
    [InlineData("""{"data":[{"id":1,"status":"Active"}]}""", "$.data[0].id: is number, the document says \"string\"")]
    [InlineData("""{"data":[{"id":"1","status":"Gone"}]}""", "$.data[0].status: \"Gone\" is not one of [\"Active\",\"Revoked\"]")]
    public void ABody_IsComparedFieldByField(string body, string? difference)
    {
        var document = JsonNode.Parse(Document)!;

        var differences = new JsonSchemaCheck(document).Differences(JsonNode.Parse(body), document["schema"]!);

        differences.Should().Equal(difference is null ? [] : [difference]);
    }

    [Theory]
    [InlineData("""{"enum":["A"],"type":["null","string"]}""", "$: null is not one of [\"A\"]")]
    [InlineData("""{"enum":["A",null],"type":["null","string"]}""", null)]
    [InlineData("""{"oneOf":[{"type":"null"},{}]}""", "$: matches 2 shapes of a oneOf")]
    [InlineData("""{"anyOf":[{"type":"null"},{}]}""", null)]
    public void Null_IsAcceptedOnlyWhereTheSchemaAllowsIt_Once(string schema, string? difference)
    {
        var differences = new JsonSchemaCheck(new JsonObject()).Differences(null, JsonNode.Parse(schema)!);

        differences.Should().Equal(difference is null ? [] : [difference]);
    }

    [Fact]
    public async Task AFailureCodeWithoutAStatus_StopsTheGeneration()
    {
        var generate = () => GenerateAsync(app => app.MapPost("/api/things", () => Results.Ok())
            .ProducesFailures("NOBODY_REGISTERED_THIS"));

        await generate.Should().ThrowAsync<InvalidOperationException>().WithMessage("*NOBODY_REGISTERED_THIS*");
    }

    [Fact]
    public async Task TwoTypesUnderOneSchemaName_StopTheGeneration()
    {
        var generate = () => GenerateAsync(app =>
        {
            app.MapPost("/api/things", (ThingEndpoint.Request request) => Results.Ok(request));
            app.MapPost("/api/other-things", (ThingRequest request) => Results.Ok(request));
        });

        await generate.Should().ThrowAsync<InvalidOperationException>().WithMessage("*'ThingRequest'*");
    }

    // 沒有角色限制的端點歸在 admin。
    private static async Task GenerateAsync(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSharedWeb();
        builder.Services.AddApiDocuments();
        await using var app = builder.Build();
        map(app);
        await app.StartAsync();

        await app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>(ApiDocuments.Admin)
            .GetOpenApiDocumentAsync();
    }

    private static class ThingEndpoint
    {
        public sealed record Request(string Name);
    }
}

// 頂層型別：名稱與 ThingEndpoint.Request 的結構名稱相同。
internal sealed record ThingRequest(int Count);
