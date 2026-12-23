using System.Buffers.Text;
using System.Text.Json;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.SharedKernel.Application;

/// <summary>Keyset position: sort key of the last item of the previous page, newest first.</summary>
public sealed record PageCursor<TId>(DateTimeOffset At, TId Id);

/// <summary>What a repository returns: up to <c>Take</c> items and the count over all pages.</summary>
public sealed record PageSlice<T>(IReadOnlyList<T> Items, int TotalCount);

/// <param name="NextCursor">Null on the last page.</param>
public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor, int TotalCount);

/// <summary>api-spec.md §2.3. The cursor is opaque to clients: base64url of a JSON object.</summary>
public sealed record PageRequest<TId>(int Size, PageCursor<TId>? After)
{
    /// <summary>One more than the page, which tells whether another page follows.</summary>
    public int Take => Size + 1;

    public Page<TView> ToPage<T, TView>(
        PageSlice<T> slice, Func<T, PageCursor<TId>> cursorOf, Func<T, TView> view)
    {
        var items = slice.Items.Take(Size).ToList();
        var nextCursor = slice.Items.Count > Size
            ? Base64Url.EncodeToString(
                JsonSerializer.SerializeToUtf8Bytes(cursorOf(items[^1]), JsonSerializerOptions.Web))
            : null;

        return new Page<TView>(items.Select(view).ToList(), nextCursor, slice.TotalCount);
    }
}

/// <summary>api-spec.md §2.3. The cursor is opaque to clients: base64url of a JSON object.</summary>
public static class PageRequest
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    public static Result<PageRequest<TId>, Failure> Parse<TId>(int? pageSize, string? cursor)
    {
        var size = pageSize ?? DefaultPageSize;
        if (size < 1)
            return FailureProvider.CreateFailure(PagingFailureCodes.ValidationErrorPageSizeTooSmall);
        if (size > MaxPageSize)
            return FailureProvider.CreateFailure(PagingFailureCodes.ValidationErrorPageSizeTooLarge);
        if (cursor is null)
            return new PageRequest<TId>(size, null);

        var after = Decode<TId>(cursor);
        if (after is null)
            return FailureProvider.CreateFailure(PagingFailureCodes.ValidationErrorCursorInvalid);

        return new PageRequest<TId>(size, after);
    }

    private static PageCursor<TId>? Decode<TId>(string value)
    {
        if (!Base64Url.IsValid(value))
            return null;

        var json = Base64Url.DecodeFromChars(value);
        if (JsonNul.IsIn(json))
            return null;

        try
        {
            var cursor = JsonSerializer.Deserialize<PageCursor<TId>>(json, JsonSerializerOptions.Web);

            return cursor is null || cursor.Id is null ? null : cursor;
        }
        catch (JsonException)
        {
            // 用戶端輸入的格式錯誤是預期情境，轉成驗證失敗。
            return null;
        }
    }
}

public static class PagingFailureCodes
{
    public const string ValidationErrorCursorInvalid = "VALIDATION_ERROR:cursor_invalid";
    public const string ValidationErrorPageSizeTooLarge = "VALIDATION_ERROR:page_size_too_large";
    public const string ValidationErrorPageSizeTooSmall = "VALIDATION_ERROR:page_size_too_small";
}
