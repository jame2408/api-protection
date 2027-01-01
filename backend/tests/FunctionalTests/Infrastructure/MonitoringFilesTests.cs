using System.Text.RegularExpressions;
using ApiKeyManagement.FunctionalTests.Messaging;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>
/// The alert rules and the dashboard name only metrics the code has: after a rename an alert would
/// never fire and a panel would stay empty, without any error.
/// </summary>
public sealed partial class MonitoringFilesTests
{
    private static readonly string Root = OpenApiDocumentTests.RepositoryRoot();

    [Theory]
    [InlineData("prometheus-rules.yaml")]
    [InlineData("grafana-dashboard.json")]
    public void EveryMetricOfOurs_ExistsInTheCode(string file)
    {
        var declared = Directory
            .EnumerateFiles(Path.Combine(Root, "backend", "src"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(path => Declared().Matches(File.ReadAllText(path)))
            .Select(match => match.Groups[1].Value.Replace('.', '_'))
            .ToHashSet(StringComparer.Ordinal);

        var used = Used().Matches(File.ReadAllText(Path.Combine(Root, "deploy", "monitoring", file)))
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        used.Should().NotBeEmpty().And.BeSubsetOf(declared);
    }

    [GeneratedRegex("\"(apikeymgmt\\.[a-z_.]+)\"")]
    private static partial Regex Declared();

    // Prometheus 在名稱後面加上單位與 _total。
    [GeneratedRegex(@"\b(apikeymgmt_[a-z_]+?)(?:_seconds)?(?:_total)?\b")]
    private static partial Regex Used();
}
