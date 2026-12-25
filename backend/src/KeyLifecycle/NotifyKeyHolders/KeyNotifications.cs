using System.Globalization;
using System.Text;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.NotifyKeyHolders;

/// <summary>One message per tenant and round. Identifies keys, never their secrets.</summary>
internal static class KeyNotifications
{
    private const int ListedKeys = 20;

    public static Notification Expiring(string tenantId, IReadOnlyList<NoticeKey> keys)
        => Build(
            tenantId, "KEY_EXPIRING", $"API 金鑰即將到期：{keys.Count} 把",
            $"有 {keys.Count} 把金鑰即將到期。快到期要建立新金鑰並換過去，輪替不會延長效期。",
            keys, key => string.Create(CultureInfo.InvariantCulture, $"到期日 {key.ExpiresAt.UtcDateTime:yyyy-MM-dd} UTC"));

    private static Notification Build(
        string tenantId, string type, string subject, string summary, IReadOnlyList<NoticeKey> keys,
        Func<NoticeKey, string> detail)
    {
        var message = new StringBuilder(summary);
        foreach (var key in keys.Take(ListedKeys))
        {
            message.Append(
                CultureInfo.InvariantCulture,
                $"\n- {key.Name}（{key.KeyId}，Consumer {key.ConsumerId}）：{detail(key)}");
        }

        if (keys.Count > ListedKeys)
            message.Append(CultureInfo.InvariantCulture, $"\n另有 {keys.Count - ListedKeys} 把未列出。");

        return new Notification(
            tenantId, subject, message.ToString(), new Dictionary<string, string>
            {
                ["type"] = type,
                ["severity"] = "Medium",
                ["keyCount"] = keys.Count.ToString(CultureInfo.InvariantCulture),
                ["recipientRole"] = "TenantAdmin",
            });
    }
}
