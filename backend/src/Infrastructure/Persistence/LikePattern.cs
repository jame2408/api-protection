namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>LIKE patterns built from user input, where % and _ must stay literal.</summary>
internal static class LikePattern
{
    /// <summary>Pass as the ILIKE escape character; EF Npgsql disables escaping without one.</summary>
    public const string EscapeCharacter = @"\";

    public static string Contains(string value)
    {
        // 跳脫字元本身要先處理。
        var escaped = value.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);

        return $"%{escaped}%";
    }
}
