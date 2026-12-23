using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Http.Features;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// The checks every request passes before binding (api-spec.md §2.2): bodies over
/// <see cref="MaxBytes"/> and U+0000 anywhere in the input are refused. The size is checked here
/// rather than by Kestrel's limit so that bodies without Content-Length get the same envelope. Runs
/// after authorization: nobody unauthenticated gets the server to hold their body.
/// </summary>
public sealed class RequestBodyLimitMiddleware(RequestDelegate next)
{
    public const int MaxBytes = 1024 * 1024;

    private const string NulCharacterCode = "VALIDATION_ERROR:nul_character";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.ContentLength > MaxBytes)
        {
            await RejectAsync(context, ApiProblem.PayloadTooLargeCode);
            return;
        }

        if (HasNulInQuery(context.Request))
        {
            await RejectAsync(context, NulCharacterCode);
            return;
        }

        if (HasBodyToRead(context))
        {
            if (await BufferBodyAsync(context) is not { } body)
            {
                await RejectAsync(context, ApiProblem.PayloadTooLargeCode);
                return;
            }

            if (JsonNul.IsIn(body.GetBuffer().AsSpan(0, (int)body.Length)))
            {
                await RejectAsync(context, NulCharacterCode);
                return;
            }
        }

        await next(context);
    }

    private static Task RejectAsync(HttpContext context, string code)
        => ApiProblem.FromFailure(FailureProvider.CreateFailure(code), context).ExecuteAsync(context);

    // 路徑中的 NUL 由伺服器本身拒絕，這裡只需看查詢字串。
    private static bool HasNulInQuery(HttpRequest request)
        => request.Query.Any(
            pair => pair.Key.Contains('\0') || pair.Value.Any(value => value?.Contains('\0') == true));

    private static bool HasBodyToRead(HttpContext context)
        => context.User.Identity?.IsAuthenticated == true
            && !HttpMethods.IsGet(context.Request.Method)
            && !HttpMethods.IsHead(context.Request.Method)
            && context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false;

    /// <returns>Null once the body exceeds the limit; otherwise the body is replaced by the copy returned.</returns>
    private static async Task<MemoryStream?> BufferBodyAsync(HttpContext context)
    {
        var buffered = new MemoryStream((int)(context.Request.ContentLength ?? 0));
        context.Response.RegisterForDispose(buffered);
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted)) > 0)
        {
            if (buffered.Length + read > MaxBytes)
                return null;

            buffered.Write(chunk, 0, read);
        }

        buffered.Position = 0;
        context.Request.Body = buffered;

        return buffered;
    }
}
