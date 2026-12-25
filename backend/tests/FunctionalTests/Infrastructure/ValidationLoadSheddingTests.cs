using System.Diagnostics.Metrics;
using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.SharedWeb;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Past the limit a validation is refused at once instead of waiting for its turn.</summary>
public sealed class ValidationLoadSheddingTests : IDisposable
{
    private readonly ServiceProvider _services = new ServiceCollection()
        .AddLogging().AddMetrics().AddProblemDetails().AddSharedWeb().BuildServiceProvider();

    private readonly TaskCompletionSource _release = new();
    private readonly ValidationLoadShedding _shedding;

    public ValidationLoadSheddingTests() => _shedding = new ValidationLoadShedding(
        Options.Create(new ValidationLoadOptions { MaxConcurrentRequests = 1 }),
        _services.GetRequiredService<IMeterFactory>());

    [Fact]
    public async Task ValidationBeyondTheLimit_Gets503WithRetryAfter()
    {
        var first = _shedding.InvokeAsync(Request(ValidateKeyEndpoint.Route), HoldAsync);
        var second = Request(ValidateKeyEndpoint.Route);

        await _shedding.InvokeAsync(second, HoldAsync);

        second.Response.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
        second.Response.Headers.RetryAfter.ToString().Should().Be("1");
        _release.SetResult();
        await first;
    }

    [Fact]
    public async Task FinishedOrFailedValidation_FreesItsPlace()
    {
        var failing = () => _shedding.InvokeAsync(
            Request(ValidateKeyEndpoint.Route), _ => throw new InvalidOperationException("boom"));
        await failing.Should().ThrowAsync<InvalidOperationException>();
        var next = Request(ValidateKeyEndpoint.Route);

        await _shedding.InvokeAsync(next, _ => Task.CompletedTask);

        next.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task PathThatRoutesToTheSameEndpoint_IsLimitedToo()
    {
        var first = _shedding.InvokeAsync(Request(ValidateKeyEndpoint.Route), HoldAsync);
        var second = Request(ValidateKeyEndpoint.Route);
        second.Request.Path = ValidateKeyEndpoint.Route + "/";

        await _shedding.InvokeAsync(second, HoldAsync);

        second.Response.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
        _release.SetResult();
        await first;
    }

    [Fact]
    public async Task OtherEndpoints_AreNotLimited()
    {
        var validation = _shedding.InvokeAsync(Request(ValidateKeyEndpoint.Route), HoldAsync);
        var other = Request("/health/ready");

        await _shedding.InvokeAsync(other, _ => Task.CompletedTask);

        other.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        _release.SetResult();
        await validation;
    }

    public void Dispose()
    {
        _shedding.Dispose();
        _services.Dispose();
    }

    private Task HoldAsync(HttpContext context) => _release.Task;

    private DefaultHttpContext Request(string route)
    {
        var context = new DefaultHttpContext { RequestServices = _services };
        context.Request.Path = route;
        context.SetEndpoint(new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse(route), 0).Build());

        return context;
    }
}
