using System.Text.RegularExpressions;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain;

/// <summary>INV-4: the shape of newly registered scope names, <c>resource:action</c>.</summary>
public static partial class ScopeName
{
    private const int MaxLength = 200;

    [GeneratedRegex(@"\A[a-z0-9._-]+:[a-z0-9._-]+\z")]
    private static partial Regex Shape();

    public static Result<string, Failure> Require(string? name)
    {
        if (name is null || name.Length > MaxLength || !Shape().IsMatch(name))
            return FailureProvider.CreateFailure(TeamFailureCodes.ValidationErrorScopeNameInvalid);

        return name;
    }
}
