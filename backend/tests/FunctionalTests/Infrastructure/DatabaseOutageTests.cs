using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.SharedWeb;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>While the database is down every request fails; the log must not grow with the traffic.</summary>
public sealed class DatabaseOutageTests : IDisposable
{
    private static readonly Exception Unreachable = new InvalidOperationException(
        "wrapped by EF Core", new NpgsqlException("connection refused", new IOException()));

    private readonly ServiceProvider _services = new ServiceCollection()
        .AddLogging().AddProblemDetails().AddSharedWeb().BuildServiceProvider();

    private readonly CapturingLoggerProvider _logs = new();
    private readonly ManualTimeProvider _clock = new();

    [Fact]
    public async Task UnreachableDatabase_Is503_AndIsLoggedOncePerInterval()
    {
        var middleware = Middleware(Unreachable);

        var responses = new List<HttpResponse>();
        for (var i = 0; i < 100; i++)
            responses.Add(await SendAsync(middleware));

        responses.Should().OnlyContain(r =>
            r.StatusCode == StatusCodes.Status503ServiceUnavailable && r.Headers.RetryAfter == "1");
        _logs.Entries.Should().ContainSingle().Which.Level.Should().Be(LogLevel.Error);

        _clock.Advance(UnhandledExceptionMiddleware.OutageLogInterval);
        await SendAsync(middleware);

        _logs.Entries.Should().HaveCount(2);
        _logs.Entries.Last().Message.Should().Contain("99 more requests");
    }

    [Fact]
    public async Task DifferentFailuresAtTheSameTime_AreEachNamedOnce()
    {
        var deadlock = new PostgresException("deadlock detected", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected);

        var failures = new Queue<Exception>([Unreachable, deadlock, Unreachable, deadlock]);
        var middleware = Middleware(() => failures.Dequeue());

        while (failures.Count > 0)
            await SendAsync(middleware);

        _logs.Entries.Select(e => e.Message).Should().HaveCount(2)
            .And.Contain(m => m.Contains(nameof(IOException)) && m.Contains("GET /probe"))
            .And.Contain(m => m.Contains(PostgresErrorCodes.DeadlockDetected));
    }

    [Fact]
    public async Task AnyOtherFailure_IsStillA500LoggedEveryTime()
    {
        var middleware = Middleware(new InvalidOperationException("bug"));

        var response = await SendAsync(middleware);
        await SendAsync(middleware);

        response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        _logs.Entries.Should().HaveCount(2).And.OnlyContain(e => e.Level == LogLevel.Error);
    }

    public void Dispose()
    {
        _services.Dispose();
        _logs.Dispose();
    }

    private UnhandledExceptionMiddleware Middleware(Exception thrown) => Middleware(() => thrown);

    private UnhandledExceptionMiddleware Middleware(Func<Exception> next)
    {
        var factory = LoggerFactory.Create(logging => logging.AddProvider(_logs));

        return new(_ => Task.FromException(next()), _clock, factory.CreateLogger<UnhandledExceptionMiddleware>());
    }

    private async Task<HttpResponse> SendAsync(UnhandledExceptionMiddleware middleware)
    {
        var context = new DefaultHttpContext { RequestServices = _services };
        context.Request.Method = "GET";
        context.Request.Path = "/probe";
        await middleware.InvokeAsync(context);

        return context.Response;
    }
}
