using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ItrqTool.Application.Editing;

/// <summary>A strict-syntax error in a JSON text.</summary>
/// <param name="Line">1-based line.</param>
/// <param name="Column">1-based column, in characters.</param>
/// <param name="Offset">0-based character offset of the error position.</param>
/// <param name="Message">What is wrong.</param>
public sealed record JsonSyntaxError(int Line, int Column, int Offset, string Message);

/// <summary>Strict JSON syntax check (RFC 8259: no comments, no trailing commas, one top-level value).</summary>
public static class JsonSyntax
{
    /// <summary>Checks <paramref name="text"/>; null when it is valid strict JSON.</summary>
    public static JsonSyntaxError? Check(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new JsonSyntaxError(1, 1, 0, "the text contains no JSON value");
        }

        var bytes = new UTF8Encoding(false).GetBytes(text);
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
            });
            while (reader.Read())
            {
            }

            return null;
        }
        catch (JsonException ex)
        {
            var line = (int)(ex.LineNumber ?? 0);
            var bytePosition = (int)(ex.BytePositionInLine ?? 0);
            var offset = ToOffset(text, line, bytePosition);
            var (l, c) = ToLineColumn(text, offset);
            return new JsonSyntaxError(l, c, offset, Describe(ex.Message));
        }
    }

    private static string Describe(string message)
    {
        // "<problem> Path: $.a | LineNumber: 1 | BytePositionInLine: 3." -> "<problem>"
        var cut = message.IndexOf(" Path: ", StringComparison.Ordinal);
        if (cut < 0) cut = message.IndexOf(" LineNumber: ", StringComparison.Ordinal);
        var problem = cut >= 0 ? message[..cut] : message;
        return problem.TrimEnd();
    }

    /// <summary>Offset of 0-based <paramref name="line"/> start plus the characters that cover <paramref name="bytePosition"/> UTF-8 bytes.</summary>
    private static int ToOffset(string text, int line, int bytePosition)
    {
        var start = 0;
        for (var i = 0; i < line; i++)
        {
            var next = text.IndexOf('\n', start);
            if (next < 0)
            {
                return text.Length;
            }

            start = next + 1;
        }

        var offset = start;
        var bytes = 0;
        while (offset < text.Length && bytes < bytePosition && text[offset] != '\n')
        {
            var length = char.IsHighSurrogate(text[offset]) && offset + 1 < text.Length ? 2 : 1;
            bytes += Encoding.UTF8.GetByteCount(text.AsSpan(offset, length));
            offset += length;
        }

        return offset;
    }

    /// <summary>1-based line and column (in characters) of <paramref name="offset"/>.</summary>
    public static (int Line, int Column) ToLineColumn(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < offset; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, offset - lineStart + 1);
    }

    /// <summary>Renders an error for display, e.g. <c>line 3, column 5: ...</c>.</summary>
    public static string Describe(JsonSyntaxError error) =>
        string.Create(CultureInfo.InvariantCulture, $"line {error.Line}, column {error.Column}: {error.Message}");
}
