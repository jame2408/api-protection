using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// The signed-out tokens this replica has refused, so that whoever keeps sending one spends the allowance
/// of their own address and not the owner's. Only refusals are kept: a sign-out is never undone, so this
/// cannot let anything through, and a token not found here is still looked up.
/// </summary>
/// <remarks>When full, nothing more is remembered until entries expire.</remarks>
public sealed class RefusedTokens(TimeProvider clock, int capacity)
{
    private readonly ConcurrentDictionary<string, Entry> _refused = new(StringComparer.Ordinal);

    public bool IsEmpty => _refused.IsEmpty;

    /// <param name="until">When the token stops being accepted anyway.</param>
    public void Remember(string token, string reason, DateTimeOffset until)
    {
        var key = KeyOf(token);
        if (_refused.Count >= capacity && !_refused.ContainsKey(key))
        {
            var now = clock.GetUtcNow();
            foreach (var (expired, entry) in _refused)
            {
                if (entry.Until <= now)
                    _refused.TryRemove(expired, out _);
            }

            if (_refused.Count >= capacity)
                return;
        }

        _refused[key] = new Entry(reason, until);
    }

    /// <returns>Why the token was refused; null when it is not remembered.</returns>
    public string? Find(string token)
        => _refused.TryGetValue(KeyOf(token), out var entry) && entry.Until > clock.GetUtcNow() ? entry.Reason : null;

    // 與作廢名單一樣只看 header.payload：簽章段可以有不只一種寫法。
    private static string KeyOf(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token[..token.LastIndexOf('.')])));

    private readonly record struct Entry(string Reason, DateTimeOffset Until);
}
