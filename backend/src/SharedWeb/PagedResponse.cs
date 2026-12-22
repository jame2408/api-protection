namespace ApiKeyManagement.SharedWeb;

/// <summary>Body of every collection query (api-spec.md §2.3).</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Data, Pagination Pagination);

/// <param name="NextCursor">Null on the last page.</param>
public sealed record Pagination(string? NextCursor, bool HasMore, int TotalCount);
