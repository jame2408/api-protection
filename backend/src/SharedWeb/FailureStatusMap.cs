using Microsoft.AspNetCore.Http;

namespace ApiKeyManagement.SharedWeb;

/// <summary>HTTP status and human-readable title for one failure code.</summary>
public sealed record FailureStatus(int Status, string Title);

/// <summary>
/// The codes one BC owns, registered as a singleton by its <c>{BC}Module</c> (ADR-031 §2).
/// </summary>
public sealed record FailureStatusMap(IReadOnlyDictionary<string, FailureStatus> Entries);

/// <summary>
/// Merges the shared codes with every registered <see cref="FailureStatusMap"/>. The same code
/// with two different statuses is a wiring defect and fails startup.
/// </summary>
public sealed class FailureStatusRegistry
{
    // 跨 BC 共用碼只在此宣告一次（ADR-031 §2）。
    private readonly Dictionary<string, FailureStatus> _entries = new(StringComparer.Ordinal)
    {
        [ApiProblem.ForbiddenCode] = new(StatusCodes.Status403Forbidden, "Forbidden"),
        [ApiProblem.AgentNotAllowedCode] = new(StatusCodes.Status403Forbidden, "Agent Not Allowed"),
        [ApiProblem.UnauthorizedCode] = new(StatusCodes.Status401Unauthorized, "Unauthorized"),
        [ApiProblem.PayloadTooLargeCode] = new(StatusCodes.Status413PayloadTooLarge, "Payload Too Large"),
        [ApiProblem.ServiceUnavailableCode] = new(StatusCodes.Status503ServiceUnavailable, "Service Unavailable"),
        [ApiProblem.RateLimitedCode] = new(StatusCodes.Status429TooManyRequests, "Too Many Requests"),
        [ApiProblem.TokenRevokedCode] = new(StatusCodes.Status401Unauthorized, "Unauthorized"),
        [ApiProblem.InternalErrorCode] = new(StatusCodes.Status500InternalServerError, "Internal Error"),
        ["NOT_FOUND"] = new(StatusCodes.Status404NotFound, "Not Found"),
        ["CONFLICT"] = new(StatusCodes.Status409Conflict, "Conflict"),
        ["INVALID_STATE_TRANSITION"] = new(StatusCodes.Status409Conflict, "Invalid State Transition"),
        ["KEY_IN_TERMINAL_STATE"] = new(StatusCodes.Status409Conflict, "Key In Terminal State"),
    };

    public FailureStatusRegistry(IEnumerable<FailureStatusMap> maps)
    {
        foreach (var (code, status) in maps.SelectMany(map => map.Entries))
        {
            if (!_entries.TryAdd(code, status) && _entries[code].Status != status.Status)
            {
                throw new InvalidOperationException(
                    $"Failure code '{code}' is registered with conflicting HTTP statuses.");
            }
        }
    }

    public FailureStatus? Find(string code) => _entries.GetValueOrDefault(code);
}
