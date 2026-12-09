using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ItrqTool.Application.Editing;

/// <summary>A property name that occurs twice in the same JSON object.</summary>
/// <param name="Path">The JSON path of the repeated property (<c>$['a'][0]['b']</c> notation, see <see cref="JsonPathLocator"/>).</param>
/// <param name="Offset">0-based character offset of the repeated (second) property name.</param>
/// <param name="Message">What is wrong.</param>
public sealed record JsonDuplicateKey(string Path, int Offset, string Message);

/// <summary>
/// Finds the first property name that is repeated within one object. Strict syntax allows it, but when the file is
/// read only the last value counts, so the earlier one is silently ignored — exactly the kind of deviation the editor
/// should surface.
/// </summary>
public static class JsonDuplicateKeys
{
    /// <summary>
    /// The first duplicate in document order; null when there is none. Run <see cref="JsonSyntax.Check"/> first: a
    /// syntax error before any duplicate also gives null.
    /// </summary>
    public static JsonDuplicateKey? Find(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = new UTF8Encoding(false).GetBytes(text);
        var frames = new Stack<Frame>();
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
            });
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                        AdvanceArrayIndex(frames);
                        frames.Push(new Frame(reader.TokenType == JsonTokenType.StartObject));
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        frames.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        var frame = frames.Peek();
                        var name = reader.GetString()!;
                        frame.Property = name;
                        if (!frame.Names.Add(name))
                        {
                            var offset = Encoding.UTF8.GetCharCount(bytes, 0, (int)reader.TokenStartIndex);
                            return new JsonDuplicateKey(
                                PathOf(frames),
                                offset,
                                string.Create(CultureInfo.InvariantCulture,
                                    $"the property \"{name}\" occurs more than once in the same object; only the last value counts when the file is read"));
                        }

                        break;
                    default:
                        AdvanceArrayIndex(frames);
                        break;
                }
            }

            return null;
        }
        catch (JsonException)
        {
            return null; // the syntax check reports this
        }
    }

    private static void AdvanceArrayIndex(Stack<Frame> frames)
    {
        if (frames.Count > 0 && !frames.Peek().IsObject)
            frames.Peek().Index++;
    }

    private static string PathOf(Stack<Frame> frames)
    {
        var builder = new StringBuilder("$");
        foreach (var frame in frames.Reverse())
        {
            if (frame.IsObject)
            {
                if (frame.Property is null) continue;
                builder.Append("['")
                    .Append(frame.Property.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal))
                    .Append("']");
            }
            else
            {
                builder.Append('[').Append(frame.Index.ToString(CultureInfo.InvariantCulture)).Append(']');
            }
        }

        return builder.ToString();
    }

    private sealed class Frame(bool isObject)
    {
        public bool IsObject { get; } = isObject;
        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);
        public string? Property { get; set; }
        public int Index { get; set; } = -1;
    }
}
