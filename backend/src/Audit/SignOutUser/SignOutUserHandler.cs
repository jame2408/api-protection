using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.SignOutUser;

public static class SignOutUserFailureCodes
{
    public const string ValidationErrorSubjectRequired = "VALIDATION_ERROR:subject_required";
    public const string ValidationErrorSubjectTooLong = "VALIDATION_ERROR:subject_too_long";
    public const string ValidationErrorReasonRequired = "VALIDATION_ERROR:reason_required";
    public const string ValidationErrorReasonTooLong = "VALIDATION_ERROR:reason_too_long";
}

/// <summary>A null member was missing from the request.</summary>
public record SignOutUserCommand(string? Subject, string? Reason);

public record SignOutUserResponse(string Subject, DateTimeOffset RevokedBefore);

public interface ISignOutUserHandler
{
    Task<Result<SignOutUserResponse, Failure>> HandleAsync(
        SignOutUserCommand command, CancellationToken cancel = default);
}

public class SignOutUserHandler(IUserSignOutRepository repository, TimeProvider clock) : ISignOutUserHandler
{
    // 權杖的 sub 超過這個長度本來就不被接受。
    private const int MaxSubjectLength = 200;

    public async Task<Result<SignOutUserResponse, Failure>> HandleAsync(
        SignOutUserCommand command, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(command.Subject))
            return FailureProvider.CreateFailure(SignOutUserFailureCodes.ValidationErrorSubjectRequired);
        if (command.Subject.Length > MaxSubjectLength)
            return FailureProvider.CreateFailure(SignOutUserFailureCodes.ValidationErrorSubjectTooLong);
        if (string.IsNullOrWhiteSpace(command.Reason))
            return FailureProvider.CreateFailure(SignOutUserFailureCodes.ValidationErrorReasonRequired);
        if (InputLimits.IsTooLong(command.Reason))
            return FailureProvider.CreateFailure(SignOutUserFailureCodes.ValidationErrorReasonTooLong);

        // 同一人的並行操作排隊：每一次都成功、各留一筆稽核，時間不倒退。
        return await repository.InSubjectScopeAsync(
            command.Subject,
            async () =>
            {
                var signOut = await repository.FindAsync(command.Subject, cancel);
                if (signOut is null)
                {
                    signOut = UserSignOut.Of(command.Subject);
                    repository.Add(signOut);
                }

                signOut.SignOut(command.Reason, clock.GetUtcNow());
                await repository.SaveChangesAsync(cancel);

                return new SignOutUserResponse(signOut.Id, signOut.RevokedBefore);
            },
            cancel);
    }
}
