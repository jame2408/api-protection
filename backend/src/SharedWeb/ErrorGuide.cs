namespace ApiKeyManagement.SharedWeb;

/// <summary>Whether and how a refused request may be sent again.</summary>
public enum RetryAdvice
{
    Never,
    AfterDelay,
    ReloadFirst,
    FixInput,
    ReSign,
    NewToken,
}

/// <summary>What one failure code means to the caller, as published in the API documents.</summary>
public sealed record ErrorExplanation(RetryAdvice Retry, string Cause, string NextStep);

/// <summary>
/// The explanations of the codes one BC owns, registered as a singleton by its <c>{BC}Module</c>.
/// Only the API documents read them; responses never carry this text. Each code is explained once:
/// the ones several BCs answer are in <see cref="SharedErrorGuide"/>.
/// </summary>
public sealed record ErrorGuide(IReadOnlyDictionary<string, ErrorExplanation> Entries);
