using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Http.Features;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// Refuses request bodies over <see cref="MaxBytes"/> (api-spec.md §2.2). Done here rather than by
/// Kestrel's limit so that bodies without Content-Length get the same envelope. Runs after
/// authorization: nobody unauthenticated gets the server to hold their body.
/// </summary>
public sealed class RequestBodyLimitMiddleware(RequestDelegate next)
{
    public const int MaxBytes = 1024 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        var declared = context.Request.ContentLength;
        if (declared > MaxBytes || (declared is null && NeedsBuffering(context) && !await TryBufferBodyAsync(context)))
        {
            await ApiProblem
                .FromFailure(FailureProvider.CreateFailure(ApiProblem.PayloadTooLargeCode), context)
                .ExecuteAsync(context);
            return;
        }

        await next(context);
    }

    private static bool NeedsBuffering(HttpContext context)
        => context.User.Identity?.IsAuthenticated == true
            && !HttpMethods.IsGet(context.Request.Method)
            && !HttpMethods.IsHead(context.Request.Method)
            && context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false;

    /// <returns>False once the body exceeds the limit; otherwise the body is replaced by a copy.</returns>
    private static async Task<bool> TryBufferBodyAsync(HttpContext context)
    {
        var buffered = new MemoryStream();
        context.Response.RegisterForDispose(buffered);
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted)) > 0)
        {
            if (buffered.Length + read > MaxBytes)
                return false;

            buffered.Write(chunk, 0, read);
        }

        buffered.Position = 0;
        context.Request.Body = buffered;

        return true;
    }
}
