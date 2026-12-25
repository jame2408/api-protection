using System.Security.Claims;
using ApiKeyManagement.Api.Middleware;
using AwesomeAssertions;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>What the pipeline does with a request body before and while an endpoint runs.</summary>
public class RequestBoundaryTests
{
    [Theory]
    [InlineData("POST", false)]
    [InlineData("GET", true)]
    [InlineData("HEAD", true)]
    public async Task BodyIsNotBuffered_ForAnonymousOrBodylessMethods(string method, bool authenticated)
    {
        var context = Request(method, authenticated);
        var original = context.Request.Body;
        var reachedNext = false;

        await new RequestBodyLimitMiddleware(_ =>
        {
            reachedNext = true;
            return Task.CompletedTask;
        }).InvokeAsync(context);

        reachedNext.Should().BeTrue();
        context.Request.Body.Should().BeSameAs(original);
        original.Position.Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(ClientAborts))]
    public async Task ClientAbort_IsNeitherAnErrorNorA500(Exception thrown, bool aborted)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(logging => logging.AddProvider(logs));
        var context = Request("POST", authenticated: true);
        context.RequestAborted = new CancellationToken(aborted);

        await new UnhandledExceptionMiddleware(
            _ => Task.FromException(thrown), TimeProvider.System, factory.CreateLogger<UnhandledExceptionMiddleware>())
            .InvokeAsync(context);

        context.Response.StatusCode.Should().NotBe(StatusCodes.Status500InternalServerError);
        logs.Entries.Should().NotContain(e => e.Level >= LogLevel.Warning);
    }

    public static TheoryData<Exception, bool> ClientAborts() => new()
    {
        { new OperationCanceledException(), true },
        { new IOException("The client reset the request stream."), true },
        { new ConnectionResetException("reset"), false },
    };

    private static DefaultHttpContext Request(string method, bool authenticated)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Body = new MemoryStream([1, 2, 3]);
        if (authenticated)
            context.User = new ClaimsPrincipal(new ClaimsIdentity("test"));

        return context;
    }
}
