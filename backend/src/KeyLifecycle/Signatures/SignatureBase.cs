using System.Globalization;
using System.Text;

namespace ApiKeyManagement.KeyLifecycle.Signatures;

/// <summary>The signature base of RFC 9421 §2.5, for components without parameters.</summary>
public static class SignatureBase
{
    /// <param name="components">In the order the signer listed them; values already canonical.</param>
    /// <param name="parameters">The signature parameters as parsed from Signature-Input.</param>
    public static string Build(
        IReadOnlyList<(string Name, string Value)> components,
        IReadOnlyList<KeyValuePair<string, object>> parameters)
    {
        var output = new StringBuilder();
        foreach (var (name, value) in components)
            output.Append(Serialize(name)).Append(": ").Append(value).Append('\n');

        // RFC 9421 §2.3：@signature-params 是依 RFC 8941 §4.1 重新序列化的結果，與簽署端的空白無關。
        output.Append("\"@signature-params\": (")
            .AppendJoin(' ', components.Select(c => Serialize(c.Name)))
            .Append(')');
        foreach (var (key, value) in parameters)
        {
            output.Append(';').Append(key);
            if (value is not true)
                output.Append('=').Append(Serialize(value));
        }

        return output.ToString();
    }

    private static string Serialize(object value) => value switch
    {
        string text => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"",
        long number => number.ToString(CultureInfo.InvariantCulture),
        decimal number => number.ToString("0.0##", CultureInfo.InvariantCulture),
        SfToken token => token.Value,
        byte[] bytes => ":" + Convert.ToBase64String(bytes) + ":",
        _ => value is true ? "?1" : "?0",
    };
}
