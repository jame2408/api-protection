using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Audit.SignOutUser;

public static class SignOutUserEndpoint
{
    public record Request(
        [property: Description("使用者 ID（權杖的 sub），區分大小寫"), Required, MaxLength(200)]
        string? Subject,
        [property: Description("登出原因"), Required, MaxLength(InputLimits.MaxTextLength)]
        string? Reason);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/users/sign-out",
            async (Request request, ISignOutUserHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(
                    new SignOutUserCommand(request.Subject, request.Reason), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"))
            .WithName("SignOutUser")
            .WithSummary("強制登出使用者")
            .WithDescription(
                "該使用者目前持有的權杖立即失效；60 秒內重新登入仍會被拒。只作廢權杖，不停用帳號；對系統帳號無效。")
            .WithTags("使用者")
            .Produces<SignOutUserResponse>()
            .ProducesFailures(
                SignOutUserFailureCodes.ValidationErrorSubjectRequired,
                SignOutUserFailureCodes.ValidationErrorSubjectTooLong,
                SignOutUserFailureCodes.ValidationErrorReasonRequired,
                SignOutUserFailureCodes.ValidationErrorReasonTooLong);
    }
}
