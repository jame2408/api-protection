namespace ApiKeyManagement.SharedKernel.Application;

/// <summary>
/// PostgreSQL stores no U+0000 in text or jsonb, so it is looked for where JSON from outside comes in.
/// </summary>
public static class JsonNul
{
    /// <summary>
    /// True when the JSON escapes a U+0000 (\u0000). A raw zero byte counts too: UTF-8 JSON has
    /// none, and it is how UTF-16 text would get past the escape check.
    /// </summary>
    public static bool IsIn(ReadOnlySpan<byte> json)
    {
        if (json.Contains((byte)0))
            return true;

        for (var i = json.IndexOf("\\u0000"u8); i >= 0; i = json.IndexOf("\\u0000"u8))
        {
            // 前面有奇數個反斜線時，這個反斜線本身是被跳脫的字面字元。
            var preceding = i - 1 - json[..i].LastIndexOfAnyExcept((byte)'\\');
            if (preceding % 2 == 0)
                return true;

            json = json[(i + 1)..];
        }

        return false;
    }
}
