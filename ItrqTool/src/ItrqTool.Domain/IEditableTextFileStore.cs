namespace ItrqTool.Domain;

/// <summary>The newline style of a text file.</summary>
public enum NewLineStyle
{
    /// <summary>Carriage return and line feed.</summary>
    CrLf,

    /// <summary>Line feed only.</summary>
    Lf,
}

/// <summary>Identifies the state of a file on disk: last write time (UTC) and length.</summary>
public sealed record FileStamp(DateTime LastWriteUtc, long Length);

/// <summary>A text file read for editing.</summary>
/// <param name="Text">The decoded text (newlines as in the file).</param>
/// <param name="HasBom">True when the file starts with a UTF-8 byte-order mark.</param>
/// <param name="NewLine">The file's newline style (CRLF when any CRLF is present, else LF).</param>
/// <param name="Stamp">The file's stamp when read.</param>
public sealed record EditableTextFile(string Text, bool HasBom, NewLineStyle NewLine, FileStamp Stamp);

/// <summary>The outcome of a read: the file, or a problem message.</summary>
public sealed record TextFileReadResult(EditableTextFile? File, string? Problem);

/// <summary>How a write ended.</summary>
public enum TextFileWriteStatus
{
    /// <summary>The file was written.</summary>
    Saved,

    /// <summary>The file changed on disk since the expected stamp; nothing was written.</summary>
    Changed,

    /// <summary>The write failed; nothing was changed.</summary>
    Failed,
}

/// <summary>The outcome of a write.</summary>
/// <param name="Status">How the write ended.</param>
/// <param name="Stamp">The new stamp after a successful write.</param>
/// <param name="Problem">The problem message after a failed write.</param>
public sealed record TextFileWriteResult(TextFileWriteStatus Status, FileStamp? Stamp, string? Problem);

/// <summary>Port: reads and writes UTF-8 text files for the JSON editor, keeping their BOM and newline style.</summary>
public interface IEditableTextFileStore
{
    /// <summary>Reads <paramref name="path"/> (strict UTF-8; BOM and newline style detected).</summary>
    TextFileReadResult Read(string path);

    /// <summary>
    /// Writes <paramref name="text"/> atomically (temp file in the same folder, then replace), converting newlines to
    /// <paramref name="newLine"/>. When the file changed since <paramref name="expectedStamp"/> and
    /// <paramref name="overwriteChanged"/> is false, nothing is written and the status is Changed.
    /// </summary>
    TextFileWriteResult Write(
        string path, string text, bool hasBom, NewLineStyle newLine, FileStamp? expectedStamp, bool overwriteChanged);

    /// <summary>
    /// Creates a new file atomically (temp file in the same folder, then a move that never overwrites). An existing
    /// file is never touched: the status is Failed. Newlines are converted to <paramref name="newLine"/>.
    /// </summary>
    TextFileWriteResult Create(string path, string text, bool hasBom, NewLineStyle newLine);
}
