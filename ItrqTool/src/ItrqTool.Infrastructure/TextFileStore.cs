using System.Text;
using ItrqTool.Domain;

namespace ItrqTool.Infrastructure;

/// <summary>
/// <see cref="IEditableTextFileStore"/> on the file system: strict UTF-8, BOM and newline style kept, atomic replace.
/// </summary>
public sealed class TextFileStore : IEditableTextFileStore
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    public TextFileReadResult Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return new TextFileReadResult(null, $"The file '{path}' does not exist.");

            var bytes = File.ReadAllBytes(path);
            var stamp = new FileStamp(info.LastWriteTimeUtc, bytes.LongLength);
            var hasBom = bytes.AsSpan().StartsWith(Bom);
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes, hasBom ? Bom.Length : 0, bytes.Length - (hasBom ? Bom.Length : 0));
            }
            catch (DecoderFallbackException)
            {
                return new TextFileReadResult(null, $"The file '{path}' is not valid UTF-8 and cannot be edited.");
            }

            var newLine = text.Contains("\r\n", StringComparison.Ordinal) ? NewLineStyle.CrLf : NewLineStyle.Lf;
            return new TextFileReadResult(new EditableTextFile(text, hasBom, newLine, stamp), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new TextFileReadResult(null, $"The file '{path}' cannot be read: {ex.Message}");
        }
    }

    public TextFileWriteResult Write(
        string path, string text, bool hasBom, NewLineStyle newLine, FileStamp? expectedStamp, bool overwriteChanged)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);
        string? temp = null;
        try
        {
            var info = new FileInfo(path);
            if (!overwriteChanged && expectedStamp is not null
                && (!info.Exists || info.LastWriteTimeUtc != expectedStamp.LastWriteUtc || info.Length != expectedStamp.Length))
            {
                return new TextFileWriteResult(TextFileWriteStatus.Changed, null, null);
            }

            var lf = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            var normalised = newLine == NewLineStyle.CrLf ? lf.Replace("\n", "\r\n", StringComparison.Ordinal) : lf;
            byte[] body;
            try
            {
                body = new UTF8Encoding(false, true).GetBytes(normalised);
            }
            catch (EncoderFallbackException)
            {
                return new TextFileWriteResult(TextFileWriteStatus.Failed, null,
                    $"The file '{path}' cannot be saved: the text contains an unpaired surrogate character that UTF-8 cannot encode.");
            }

            var content = hasBom ? Bom.Concat(body).ToArray() : body;

            var directory = info.DirectoryName ?? ".";
            temp = Path.Combine(directory, "." + info.Name + "." + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllBytes(temp, content);

            if (info.Exists)
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
            temp = null;

            var written = new FileInfo(path);
            return new TextFileWriteResult(
                TextFileWriteStatus.Saved, new FileStamp(written.LastWriteTimeUtc, written.Length), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new TextFileWriteResult(TextFileWriteStatus.Failed, null, $"The file '{path}' cannot be saved: {ex.Message}");
        }
        finally
        {
            if (temp is not null)
            {
                try { File.Delete(temp); } catch (Exception) { /* best effort: a leftover temp file is harmless */ }
            }
        }
    }

    public TextFileWriteResult Create(string path, string text, bool hasBom, NewLineStyle newLine)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);
        string? temp = null;
        try
        {
            var info = new FileInfo(path);
            if (info.Exists)
                return new TextFileWriteResult(TextFileWriteStatus.Failed, null, $"The file '{path}' already exists.");

            var lf = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            var normalised = newLine == NewLineStyle.CrLf ? lf.Replace("\n", "\r\n", StringComparison.Ordinal) : lf;
            byte[] body;
            try
            {
                body = new UTF8Encoding(false, true).GetBytes(normalised);
            }
            catch (EncoderFallbackException)
            {
                return new TextFileWriteResult(TextFileWriteStatus.Failed, null,
                    $"The file '{path}' cannot be created: the text contains an unpaired surrogate character that UTF-8 cannot encode.");
            }

            var content = hasBom ? Bom.Concat(body).ToArray() : body;
            var directory = info.DirectoryName ?? ".";
            temp = Path.Combine(directory, "." + info.Name + "." + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllBytes(temp, content);

            // Without overwrite: a file that appeared in the meantime makes the move fail instead of being replaced.
            File.Move(temp, path, overwrite: false);
            temp = null;

            var created = new FileInfo(path);
            return new TextFileWriteResult(
                TextFileWriteStatus.Saved, new FileStamp(created.LastWriteTimeUtc, created.Length), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new TextFileWriteResult(TextFileWriteStatus.Failed, null, $"The file '{path}' cannot be created: {ex.Message}");
        }
        finally
        {
            if (temp is not null)
            {
                try { File.Delete(temp); } catch (Exception) { /* best effort: a leftover temp file is harmless */ }
            }
        }
    }
}
