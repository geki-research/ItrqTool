using System.Text;
using System.Text.Json;

namespace ItrqTool.Application.Editing;

/// <summary>A string literal found in a JSON text.</summary>
/// <param name="Start">Offset of the opening quote.</param>
/// <param name="Length">Length of the literal including both quotes.</param>
/// <param name="Value">The unescaped value.</param>
/// <param name="PropertyName">For a value: the property that owns it (the array's property for an element); null at the top level. For a key: the key itself.</param>
/// <param name="IsPropertyName">True when the literal is a property name.</param>
public sealed record JsonStringHit(int Start, int Length, string Value, string? PropertyName, bool IsPropertyName)
{
    /// <summary>Offset just after the closing quote.</summary>
    public int End => Start + Length;
}

/// <summary>Finds the JSON string literal around a caret. A lexical scan: it also works on text that is not valid JSON.</summary>
public static class JsonStringAtCaret
{
    /// <summary>
    /// The terminated string literal that contains <paramref name="caret"/>; a caret directly before the opening quote
    /// or directly after the closing quote counts as inside. Null when there is none.
    /// </summary>
    public static JsonStringHit? Find(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var hit in Scan(text))
        {
            if (caret >= hit.Start && caret <= hit.End)
            {
                return hit;
            }
            if (hit.Start > caret)
            {
                break;
            }
        }

        return null;
    }

    private sealed class Frame(bool isObject, string? lastKey)
    {
        public bool IsObject { get; } = isObject;
        public string? LastKey { get; set; } = lastKey;
    }

    /// <summary>All terminated string literals in order.</summary>
    public static IEnumerable<JsonStringHit> Scan(string text)
    {
        var frames = new Stack<Frame>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            switch (c)
            {
                case '{':
                    frames.Push(new Frame(true, null));
                    i++;
                    break;
                case '[':
                    frames.Push(new Frame(false, frames.Count > 0 ? frames.Peek().LastKey : null));
                    i++;
                    break;
                case '}':
                case ']':
                    if (frames.Count > 0)
                    {
                        frames.Pop();
                    }
                    i++;
                    break;
                case '"':
                    var end = FindClosingQuote(text, i);
                    if (end < 0)
                    {
                        // Unterminated: a JSON string cannot span lines, so skip to the line end and resume after it.
                        var lineEnd = text.IndexOf('\n', i);
                        i = lineEnd < 0 ? text.Length : lineEnd + 1;
                        break;
                    }

                    var literal = text.Substring(i, end - i + 1);
                    var value = Unescape(literal);
                    var top = frames.Count > 0 ? frames.Peek() : null;
                    var isKey = top is { IsObject: true } && NextNonWhitespace(text, end + 1) == ':';
                    if (isKey)
                    {
                        top!.LastKey = value;
                    }

                    yield return new JsonStringHit(i, literal.Length, value, isKey ? value : top?.LastKey, isKey);
                    i = end + 1;
                    break;
                default:
                    i++;
                    break;
            }
        }
    }

    private static int FindClosingQuote(string text, int openingQuote)
    {
        for (var i = openingQuote + 1; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '\\':
                    i++;
                    break;
                case '"':
                    return i;
                case '\n':
                    return -1; // a JSON string cannot span lines
            }
        }

        return -1;
    }

    private static char NextNonWhitespace(string text, int from)
    {
        for (var i = from; i < text.Length; i++)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                return text[i];
            }
        }

        return '\0';
    }

    private static string Unescape(string literal)
    {
        try
        {
            return JsonSerializer.Deserialize<string>(literal) ?? string.Empty;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Invalid escape while the user is typing: show the raw content.
            return literal.Length >= 2 ? literal[1..^1] : string.Empty;
        }
    }

    /// <summary>The JSON-escaped form of <paramref name="value"/> for use between quotes (backslash and quote escaped).</summary>
    public static string Escape(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var builder = new StringBuilder(value.Length + 8);
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default: builder.Append(c); break;
            }
        }

        return builder.ToString();
    }
}
