using System.ComponentModel;
using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.SharedWeb;

/// <summary>Body of every collection query (api-spec.md §2.3).</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Data, Pagination Pagination);

/// <param name="NextCursor">Null on the last page.</param>
public sealed record Pagination(
    [property: Description("下一頁的游標；最後一頁為 null")]
    string? NextCursor,
    bool HasMore,
    [property: Description("符合篩選條件的總筆數，不是本頁筆數")]
    int TotalCount);

/// <summary>
/// How the API documents describe the two paging parameters; endpoints sharing these texts share one
/// definition there.
/// </summary>
public static class PagingParameterDescriptions
{
    public const string PageSize = "每頁筆數，1 到 100，預設 20";
    public const string Cursor = "上一頁回應的 pagination.nextCursor；第一頁不帶";
}

public static class PagedResponseExtensions
{
    public static PagedResponse<T> ToResponse<T>(this Page<T> page)
        => new(page.Items, new Pagination(page.NextCursor, page.NextCursor is not null, page.TotalCount));
}
