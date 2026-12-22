using ApiKeyManagement.Infrastructure.Events;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>api-spec.md §2.4: every response carries X-Correlation-Id.</summary>
public class CorrelationIdMiddleware(RequestDelegate next)
{
    private const string HeaderName = "X-Correlation-Id";

    public Task InvokeAsync(HttpContext context)
    {
        var correlationId = Guid.TryParse(context.Request.Headers[HeaderName], out var supplied)
                            && supplied != Guid.Empty
            ? supplied
            : Guid.NewGuid();
        context.Items[HttpEventMetadataAccessor.CorrelationIdItemKey] = correlationId;

        // 在回應送出前才寫 header，例外處理器清過回應也不會遺失。
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId.ToString();
            return Task.CompletedTask;
        });

        return next(context);
    }
}
