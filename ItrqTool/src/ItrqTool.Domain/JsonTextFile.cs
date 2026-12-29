using System.Text;

namespace ItrqTool.Domain;

/// <summary>
/// Reads a JSON file as text. A file in another encoding (e.g. saved by an editor in the Windows code page) is refused:
/// <see cref="File.ReadAllText(string)"/> would silently turn "ü" into "\uFFFD". UTF-16 and UTF-32 files are read when
/// they start with a byte order mark.
/// </summary>
public static class JsonTextFile
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    /// <exception cref="NotUtf8Exception">The file is not saved as UTF-8.</exception>
    public static string Read(string path) => Decode(File.ReadAllBytes(path), path);

    /// <exception cref="NotUtf8Exception">The file is not saved as UTF-8.</exception>
    public static async Task<string> ReadAsync(string path, CancellationToken ct)
        => Decode(await File.ReadAllBytesAsync(path, ct), path);

    private static string Decode(byte[] bytes, string path)
    {
        if (StartsWith(bytes, 0xFF, 0xFE) || StartsWith(bytes, 0xFE, 0xFF) || StartsWith(bytes, 0, 0, 0xFE, 0xFF))
        {
            using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        var start = StartsWith(bytes, Utf8Bom) ? Utf8Bom.Length : 0;
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, start, bytes.Length - start);
        }
        catch (DecoderFallbackException ex)
        {
            throw new NotUtf8Exception(path, ex);
        }
    }

    private static bool StartsWith(byte[] bytes, params byte[] mark) => bytes.AsSpan().StartsWith(mark);
}

/// <summary>A text file is not saved as UTF-8. The message names the file and is meant for the user.</summary>
public sealed class NotUtf8Exception(string path, Exception inner)
    : IOException($"The file '{path}' is not saved as UTF-8. Save it as UTF-8 and try again.", inner);
