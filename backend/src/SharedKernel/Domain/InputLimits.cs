namespace ApiKeyManagement.SharedKernel.Domain;

/// <summary>api-spec.md §2.7: caller-supplied text is stored and republished in events, so it is bounded.</summary>
public static class InputLimits
{
    /// <summary>reason / resolution / description.</summary>
    public const int MaxTextLength = 1000;

    public static bool IsTooLong(string? text) => text?.Length > MaxTextLength;
}
