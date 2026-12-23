using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.SharedWeb;

/// <summary>Body of every collection query (api-spec.md §2.3).</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Data, Pagination Pagination);

/// <param name="NextCursor">Null on the last page.</param>
public sealed record Pagination(string? NextCursor, bool HasMore, int TotalCount);

public static class PagedResponseExtensions
{
    public static PagedResponse<T> ToResponse<T>(this Page<T> page)
        => new(page.Items, new Pagination(page.NextCursor, page.NextCursor is not null, page.TotalCount));
}
