using System.Net;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>The API documents in docs/api are generated from the endpoints (ADR-060).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OpenApiDocumentTests(MessagingFixture fixture)
{
    private const string UpdateVariable = "UPDATE_OPENAPI";

    private static readonly JsonSerializerOptions FileFormat = new()
    {
        WriteIndented = true,
        // 每行一個欄位讓差異看得懂；縮排取最小，檔案是給人與 AI 整份讀的。
        IndentSize = 1,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Theory]
    [InlineData("integration")]
    [InlineData("admin")]
    public async Task TheCommittedDocument_IsWhatTheCodeGenerates(string name)
    {
        var generated = (await GenerateAsync(name)).ToJsonString(FileFormat) + "\n";
        var path = Path.Combine(RepositoryRoot(), "docs", "api", $"{name}.openapi.json");
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, generated);
        }

        var committed = File.Exists(path) ? await File.ReadAllTextAsync(path) : string.Empty;

        // 不用 Should().Be：整份文件印在失敗訊息裡反而看不到原因。
        (committed == generated).Should().BeTrue(
            "docs/api/{0}.openapi.json differs from the endpoints; regenerate it with "
            + "`{1}=1 dotnet test backend/tests/FunctionalTests/ --filter \"FullyQualifiedName~OpenApiDocumentTests\"` "
            + "and commit the result", name, UpdateVariable);
    }

    [Fact]
    public async Task EveryApiEndpoint_IsInExactlyOneDocument()
    {
        var documented = new List<string>();
        foreach (var name in new[] { "integration", "admin" })
        {
            foreach (var (path, item) in (await GenerateAsync(name))["paths"]!.AsObject())
                documented.AddRange(item!.AsObject().Select(o => $"{o.Key.ToUpperInvariant()} {path}"));
        }

        documented.Should().OnlyHaveUniqueItems()
            .And.BeEquivalentTo(ApiEndpoints().Select(OpenApiContract.Operation));
    }

    [Fact]
    public void EveryEndpoint_DeclaresWhatItAnswers()
    {
        var endpoints = ApiEndpoints().ToDictionary(OpenApiContract.Operation);

        endpoints
            .Where(e => Missing(e.Value).Count > 0)
            .Select(e => $"{e.Key}: {string.Join(", ", Missing(e.Value))}")
            .Should().BeEmpty();

        endpoints.Values.Select(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName)
            .Where(n => n is not null).Should().OnlyHaveUniqueItems();
    }

    // 依文件找出分頁端點：新增的分頁端點自動納入。
    [Fact]
    public async Task EveryPagedCollection_AnswersTheThreeDeclaredPagingFailures()
    {
        var tenantId = $"paged-{Guid.NewGuid():N}";
        var consumerId = "c-" + tenantId;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var context = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
            context.AddSeedTenant(tenantId);
            context.AddSeedConsumer(consumerId, tenantId);
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        }

        var paged = new List<string>();
        foreach (var name in new[] { "integration", "admin" })
        {
            var document = await GenerateAsync(name);
            var check = new JsonSchemaCheck(document);
            paged.AddRange(document["paths"]!.AsObject()
                .Where(p => p.Value!["get"]?["parameters"]?.AsArray()
                    .Any(q => check.Resolve(q!)["name"]!.GetValue<string>() == "cursor") == true)
                .Select(p => p.Key));
        }

        paged.Should().NotBeEmpty();
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreatePlatformAdminToken());
        foreach (var path in paged)
        {
            var url = path.Replace("{tenantId}", tenantId, StringComparison.Ordinal)
                .Replace("{consumerId}", consumerId, StringComparison.Ordinal);
            foreach (var (query, errorCode) in new[]
                     {
                         ("pageSize=0", "VALIDATION_ERROR:page_size_too_small"),
                         ("pageSize=101", "VALIDATION_ERROR:page_size_too_large"),
                         ("cursor=!", "VALIDATION_ERROR:cursor_invalid"),
                     })
            {
                using var response = await client.GetAsync($"{url}?{query}");
                var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

                body["errorCode"]!.GetValue<string>().Should().Be(errorCode, "{0}?{1}", path, query);
            }
        }
    }

    [Theory]
    [InlineData("integration")]
    [InlineData("admin")]
    public async Task OutsideDevelopment_TheDocumentsAreNotServed(string name)
    {
        await using var development = fixture.Factory.WithWebHostBuilder(_ => { });
        await using var production = fixture.Factory.WithWebHostBuilder(
            builder => builder.UseEnvironment("Production"));
        using var served = development.CreateClient();
        using var hidden = production.CreateClient();

        using var inDevelopment = await served.GetAsync($"/openapi/{name}.json");
        using var inProduction = await hidden.GetAsync($"/openapi/{name}.json");

        inDevelopment.StatusCode.Should().Be(HttpStatusCode.OK);
        inProduction.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static List<string> Missing(Endpoint endpoint)
    {
        var missing = new List<string>();
        if (endpoint.Metadata.GetMetadata<IEndpointNameMetadata>() is null)
            missing.Add("WithName");
        if (endpoint.Metadata.GetMetadata<IEndpointSummaryMetadata>() is null)
            missing.Add("WithSummary");
        if (endpoint.Metadata.GetMetadata<ITagsMetadata>() is null)
            missing.Add("WithTags");
        if (!endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().Any(m => m.StatusCode is >= 200 and < 300))
            missing.Add("Produces");
        if (!OpenApiContract.IsDeclared(endpoint))
            missing.Add("ProducesFailures");

        return missing;
    }

    private IEnumerable<RouteEndpoint> ApiEndpoints()
        => fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(OpenApiContract.IsApi);

    private async Task<JsonNode> GenerateAsync(string name)
    {
        var document = await fixture.Factory.Services
            .GetRequiredKeyedService<IOpenApiDocumentProvider>(name)
            .GetOpenApiDocumentAsync();

        return JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1))!;
    }

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CLAUDE.md")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
