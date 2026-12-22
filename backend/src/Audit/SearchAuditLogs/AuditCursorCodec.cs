using System.Buffers.Text;
using System.Text.Json;
using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit.SearchAuditLogs;

/// <summary>Opaque to clients: base64url of a JSON object.</summary>
internal static class AuditCursorCodec
{
    public static string Encode(AuditCursor cursor) =>
        Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(cursor, JsonSerializerOptions.Web));

    /// <returns>Null when the value is not a cursor this API issued.</returns>
    public static AuditCursor? Decode(string value)
    {
        if (!Base64Url.IsValid(value))
            return null;

        try
        {
            var cursor = JsonSerializer.Deserialize<AuditCursor>(
                Base64Url.DecodeFromChars(value), JsonSerializerOptions.Web);

            return cursor is null || cursor.EventId == Guid.Empty ? null : cursor;
        }
        catch (JsonException)
        {
            // 用戶端輸入的格式錯誤是預期情境，轉成驗證失敗。
            return null;
        }
    }
}
