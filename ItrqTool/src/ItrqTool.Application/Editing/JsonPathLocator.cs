using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ItrqTool.Application.Editing;

/// <summary>
/// Finds the offset of the value a JSON path points to (<c>$</c>, <c>.name</c>, <c>['other name']</c>, <c>[index]</c>,
/// the notation of JsonDuplicateKeys' problem paths). Used by "Go to problem".
/// </summary>
public static class JsonPathLocator
{
    private readonly record struct Segment(string? Name, int Index);

    /// <summary>Offset of the first character of the value at <paramref name="path"/>; null when the path is not found.</summary>
    public static int? Find(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);
        var segments = ParsePath(path);
        if (segments is null)
        {
            return null;
        }

        var position = SkipWhitespace(text, 0);
        return Locate(text, ref position, segments, 0);
    }

    /// <summary>The path with its last segment removed, or null when it is the root or not parsable.</summary>
    public static string? Parent(string path)
    {
        var segments = ParsePath(path);
        if (segments is null || segments.Count == 0)
        {
            return null;
        }

        var builder = new StringBuilder("$");
        foreach (var s in segments.Take(segments.Count - 1))
        {
            if (s.Name is null)
            {
                builder.Append('[').Append(s.Index.ToString(CultureInfo.InvariantCulture)).Append(']');
            }
            else
            {
                builder.Append("['").Append(s.Name.Replace("\\", "\\\\", StringComparison.Ordinal)
                    .Replace("'", "\\'", StringComparison.Ordinal)).Append("']");
            }
        }

        return builder.ToString();
    }

    private static List<Segment>? ParsePath(string path)
    {
        if (!path.StartsWith('$'))
        {
            return null;
        }

        var segments = new List<Segment>();
        var i = 1;
        while (i < path.Length)
        {
            if (path[i] == '.')
            {
                var start = ++i;
                while (i < path.Length && path[i] != '.' && path[i] != '[')
                {
                    i++;
                }

                if (i == start)
                {
                    return null;
                }

                segments.Add(new Segment(path[start..i], 0));
            }
            else if (path[i] == '[' && i + 1 < path.Length && path[i + 1] == '\'')
            {
                var name = new StringBuilder();
                i += 2;
                var closed = false;
                while (i < path.Length)
                {
                    if (path[i] == '\\' && i + 1 < path.Length)
                    {
                        name.Append(path[i + 1]);
                        i += 2;
                    }
                    else if (path[i] == '\'' && i + 1 < path.Length && path[i + 1] == ']')
                    {
                        i += 2;
                        closed = true;
                        break;
                    }
                    else
                    {
                        name.Append(path[i++]);
                    }
                }

                if (!closed)
                {
                    return null;
                }

                segments.Add(new Segment(name.ToString(), 0));
            }
            else if (path[i] == '[')
            {
                var close = path.IndexOf(']', i);
                if (close < 0 || !int.TryParse(path.AsSpan(i + 1, close - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var index))
                {
                    return null;
                }

                segments.Add(new Segment(null, index));
                i = close + 1;
            }
            else
            {
                return null;
            }
        }

        return segments;
    }

    private static int? Locate(string text, ref int position, List<Segment> segments, int depth)
    {
        if (depth == segments.Count)
        {
            return position < text.Length ? position : null;
        }

        if (position >= text.Length)
        {
            return null;
        }

        var segment = segments[depth];
        if (segment.Name is not null)
        {
            if (text[position] != '{')
            {
                return null;
            }

            position++;
            while (true)
            {
                position = SkipWhitespace(text, position);
                if (position >= text.Length || text[position] != '"')
                {
                    return null;
                }

                var end = ClosingQuote(text, position);
                if (end < 0)
                {
                    return null;
                }

                var key = Unescape(text.Substring(position, end - position + 1));
                position = SkipWhitespace(text, end + 1);
                if (position >= text.Length || text[position] != ':')
                {
                    return null;
                }

                position = SkipWhitespace(text, position + 1);
                if (string.Equals(key, segment.Name, StringComparison.Ordinal))
                {
                    return Locate(text, ref position, segments, depth + 1);
                }

                if (!SkipValue(text, ref position))
                {
                    return null;
                }

                position = SkipWhitespace(text, position);
                if (position < text.Length && text[position] == ',')
                {
                    position++;
                    continue;
                }

                return null;
            }
        }

        if (text[position] != '[')
        {
            return null;
        }

        position++;
        for (var index = 0; ; index++)
        {
            position = SkipWhitespace(text, position);
            if (position >= text.Length || text[position] == ']')
            {
                return null;
            }

            if (index == segment.Index)
            {
                return Locate(text, ref position, segments, depth + 1);
            }

            if (!SkipValue(text, ref position))
            {
                return null;
            }

            position = SkipWhitespace(text, position);
            if (position < text.Length && text[position] == ',')
            {
                position++;
                continue;
            }

            return null;
        }
    }

    private static bool SkipValue(string text, ref int position)
    {
        if (position >= text.Length)
        {
            return false;
        }

        switch (text[position])
        {
            case '"':
                var end = ClosingQuote(text, position);
                if (end < 0)
                {
                    return false;
                }
                position = end + 1;
                return true;
            case '{':
            case '[':
                var depth = 0;
                while (position < text.Length)
                {
                    var c = text[position];
                    if (c == '"')
                    {
                        var close = ClosingQuote(text, position);
                        if (close < 0)
                        {
                            return false;
                        }
                        position = close + 1;
                        continue;
                    }

                    position++;
                    if (c is '{' or '[')
                    {
                        depth++;
                    }
                    else if (c is '}' or ']')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return true;
                        }
                    }
                }
                return false;
            default:
                var start = position;
                while (position < text.Length && text[position] is not (',' or '}' or ']') && !char.IsWhiteSpace(text[position]))
                {
                    position++;
                }
                return position > start;
        }
    }

    private static int ClosingQuote(string text, int openingQuote)
    {
        for (var i = openingQuote + 1; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == '"')
            {
                return i;
            }
        }

        return -1;
    }

    private static int SkipWhitespace(string text, int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position]))
        {
            position++;
        }

        return position;
    }

    private static string Unescape(string literal)
    {
        try
        {
            return JsonSerializer.Deserialize<string>(literal) ?? string.Empty;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return literal.Length >= 2 ? literal[1..^1] : string.Empty;
        }
    }
}
