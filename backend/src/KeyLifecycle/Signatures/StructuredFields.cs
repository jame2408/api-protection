using System.Globalization;
using System.Text;

namespace ApiKeyManagement.KeyLifecycle.Signatures;

public sealed record SfToken(string Value);

public sealed record SfItem(object Value, IReadOnlyList<KeyValuePair<string, object>> Parameters);

/// <param name="Value">The bare item; null for an inner list.</param>
/// <param name="Items">The inner list; null for an item.</param>
public sealed record SfMember(
    object? Value, IReadOnlyList<SfItem>? Items, IReadOnlyList<KeyValuePair<string, object>> Parameters);

/// <summary>
/// The dictionary parser of RFC 8941 §4.2. Bare items are <see cref="long"/>, <see cref="decimal"/>,
/// <see cref="string"/>, <see cref="SfToken"/>, byte[] or <see cref="bool"/>. Stricter than the RFC in one
/// point: a repeated key fails instead of replacing the earlier one, so two parsers cannot read one field
/// differently.
/// </summary>
public static class StructuredFields
{
    public const int MaxLength = 4096;

    public static bool TryParseDictionary(string? input, out IReadOnlyList<KeyValuePair<string, SfMember>> members)
    {
        members = [];
        if (input is null || input.Length > MaxLength)
            return false;

        var parsed = new Parser(input).ParseDictionary();
        if (parsed is null)
            return false;

        members = parsed;
        return true;
    }

    private sealed class Parser(string input)
    {
        private int _at;

        private bool End => _at >= input.Length;

        // NUL 代表結尾；輸入中的 NUL 不符任何文法，同樣失敗。
        private char Peek => End ? '\0' : input[_at];

        private bool Take(char expected)
        {
            if (End || input[_at] != expected)
                return false;

            _at++;
            return true;
        }

        private void SkipSpaces()
        {
            while (Take(' ')) { }
        }

        private void SkipOptionalWhitespace()
        {
            while (Take(' ') || Take('\t')) { }
        }

        public List<KeyValuePair<string, SfMember>>? ParseDictionary()
        {
            var members = new List<KeyValuePair<string, SfMember>>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            SkipSpaces();
            while (!End)
            {
                var key = ParseKey();
                if (key is null || !keys.Add(key))
                    return null;

                var member = Take('=') ? ParseItemOrInnerList() : ParseBooleanMember();
                if (member is null)
                    return null;
                members.Add(new(key, member));

                SkipOptionalWhitespace();
                if (End)
                    return members;
                if (!Take(','))
                    return null;
                SkipOptionalWhitespace();
                if (End)
                    return null;
            }

            return members;
        }

        private SfMember? ParseBooleanMember()
        {
            var parameters = ParseParameters();
            return parameters is null ? null : new SfMember(true, null, parameters);
        }

        private SfMember? ParseItemOrInnerList()
        {
            if (!Take('('))
                return ParseItem() is { } item ? new SfMember(item.Value, null, item.Parameters) : null;

            var items = new List<SfItem>();
            while (!End)
            {
                SkipSpaces();
                if (Take(')'))
                {
                    var parameters = ParseParameters();
                    return parameters is null ? null : new SfMember(null, items, parameters);
                }

                if (ParseItem() is not { } item || Peek is not (' ' or ')'))
                    return null;
                items.Add(item);
            }

            return null;
        }

        private SfItem? ParseItem()
        {
            var value = ParseBareItem();
            if (value is null)
                return null;

            var parameters = ParseParameters();
            return parameters is null ? null : new SfItem(value, parameters);
        }

        private List<KeyValuePair<string, object>>? ParseParameters()
        {
            var parameters = new List<KeyValuePair<string, object>>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            while (Take(';'))
            {
                SkipSpaces();
                var key = ParseKey();
                if (key is null || !keys.Add(key))
                    return null;

                var value = Take('=') ? ParseBareItem() : true;
                if (value is null)
                    return null;
                parameters.Add(new(key, value));
            }

            return parameters;
        }

        private string? ParseKey()
        {
            if (!(char.IsAsciiLetterLower(Peek) || Peek == '*'))
                return null;

            var start = _at;
            while (char.IsAsciiLetterLower(Peek) || char.IsAsciiDigit(Peek) || Peek is '_' or '-' or '.' or '*')
                _at++;

            return input[start.._at];
        }

        private object? ParseBareItem() => Peek switch
        {
            '-' => ParseNumber(),
            >= '0' and <= '9' => ParseNumber(),
            '"' => ParseString(),
            ':' => ParseByteSequence(),
            '?' => ParseBoolean(),
            var c when char.IsAsciiLetter(c) || c == '*' => ParseToken(),
            _ => null,
        };

        private object? ParseNumber()
        {
            var start = _at;
            Take('-');
            var digits = _at;
            while (char.IsAsciiDigit(Peek))
                _at++;
            var integerDigits = _at - digits;
            if (integerDigits == 0)
                return null;

            if (!Take('.'))
            {
                return integerDigits <= 15
                    ? long.Parse(input.AsSpan(start, _at - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
                    : null;
            }

            var fraction = _at;
            while (char.IsAsciiDigit(Peek))
                _at++;

            return integerDigits <= 12 && _at - fraction is >= 1 and <= 3
                ? decimal.Parse(
                    input.AsSpan(start, _at - start),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture)
                : null;
        }

        private string? ParseString()
        {
            _at++;
            var output = new StringBuilder();
            while (!End)
            {
                var c = input[_at++];
                if (c == '"')
                    return output.ToString();
                if (c == '\\')
                {
                    if (Peek is not ('"' or '\\'))
                        return null;
                    c = input[_at++];
                }
                else if (c is < ' ' or > '~')
                {
                    return null;
                }

                output.Append(c);
            }

            return null;
        }

        private SfToken ParseToken()
        {
            var start = _at++;
            while (char.IsAsciiLetterOrDigit(Peek) || "!#$%&'*+-.^_`|~:/".Contains(Peek, StringComparison.Ordinal))
                _at++;

            return new SfToken(input[start.._at]);
        }

        private byte[]? ParseByteSequence()
        {
            _at++;
            var start = _at;
            while (char.IsAsciiLetterOrDigit(Peek) || Peek is '+' or '/' or '=')
                _at++;
            var content = input[start.._at];
            if (!Take(':'))
                return null;

            // RFC 允許省略 padding；空白已在上面的字元集排除。
            var padded = content.PadRight((content.Length + 3) / 4 * 4, '=');
            var buffer = new byte[padded.Length / 4 * 3];

            return Convert.TryFromBase64String(padded, buffer, out var written) ? buffer[..written] : null;
        }

        private bool? ParseBoolean()
        {
            _at++;
            if (Take('1'))
                return true;

            return Take('0') ? false : null;
        }
    }
}
