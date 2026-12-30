using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using ItrqTool.Domain;

namespace ItrqTool.Tasks;

/// <summary>
/// Terminal task. Copies a working-dir input file to an external destination folder
/// under a caller-specified file name. Dual of <c>StaticFileSource</c>.
/// A relative <c>destinationFolder</c> is resolved against <c>AppContext.BaseDirectory</c>;
/// an absolute path is used as-is. The destination folder is created if absent.
/// <para>
/// <c>destinationFileName</c> may contain placeholders of the form <c>[[name]]</c> (names matched
/// case-insensitively): <c>[[fileNameInclExt]]</c> / <c>[[fileNameExclExt]]</c> → the input file's
/// name with / without extension (e.g. keep the timestamped name an upstream task gave it), and
/// <c>[[lastModifiedTimestamp]]</c> → the input file's local last-write time as
/// <c>yyyyMMdd-HHmmss</c>. Last-write rather than creation time because NTFS file tunneling can carry
/// a previous run's creation time onto a re-created working-dir file. The former
/// <c>[[timestamp]]</c> fails with a "was renamed" message; any other unknown placeholder or a
/// malformed one (leftover <c>[[</c> / <c>]]</c>) fails the task and nothing is written.
/// </para>
/// <para>The destination file is replaced only once the copy is complete.</para>
/// </summary>
public sealed partial class StaticFileSinkTask : IWorkflowTask
{
    private const string TimestampFormat = "yyyyMMdd-HHmmss";

    public string TaskType => "StaticFileSink";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            if (!ctx.InputPaths.TryGetValue("input", out var inputPath) || string.IsNullOrEmpty(inputPath))
            {
                messages.Add(new(MessageSeverity.Error,
                    "Required input missing or empty: input.", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            if (!ctx.Parameters.TryGetValue("destinationFolder", out var rawFolder) || string.IsNullOrEmpty(rawFolder))
            {
                messages.Add(new(MessageSeverity.Error,
                    "Required parameter missing or empty: destinationFolder.", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            if (!ctx.Parameters.TryGetValue("destinationFileName", out var rawFileName) || string.IsNullOrEmpty(rawFileName))
            {
                messages.Add(new(MessageSeverity.Error,
                    "Required parameter missing or empty: destinationFileName.", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            if (!File.Exists(inputPath))
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Input file not found: {inputPath}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            var inputLastWrite = File.GetLastWriteTime(inputPath);
            if (!TryExpandPlaceholders(rawFileName, Path.GetFileName(inputPath), inputLastWrite,
                    out var fileName, out var expanded, out var error))
            {
                messages.Add(new(MessageSeverity.Error, error!, DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var resolvedFolder = Path.IsPathRooted(rawFolder)
                ? rawFolder
                : Path.Combine(AppContext.BaseDirectory, rawFolder);

            var destination = Path.Combine(resolvedFolder, fileName);

            // Only possible when the destination is the workflow's own working folder.
            if (ctx.TakenOutputPaths.TryGetValue(Path.GetFullPath(destination), out var otherTask))
            {
                messages.Add(new(MessageSeverity.Error,
                    $"The destination {destination} is the file of task '{otherTask}' in the workflow's working folder; it " +
                    "would be replaced. Choose another destinationFolder or destinationFileName.", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            Directory.CreateDirectory(resolvedFolder);

            await CopyAsync(inputPath, resolvedFolder, destination, ct);

            var placed = $"Placed {Path.GetFileName(inputPath)} → {destination}.";
            if (expanded)
                placed += $" (timestamp from input last-write time: {inputLastWrite.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)})";
            messages.Add(new(MessageSeverity.Info, placed, DateTimeOffset.Now));
            return new TaskResult(Succeeded: true, messages, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    // Copies next to the destination first, so that a copy that fails midway leaves the delivered file as it was.
    private static async Task CopyAsync(string input, string folder, string destination, CancellationToken ct)
    {
        var temporary = Path.Combine(folder, $"~{Guid.NewGuid():N}"[..13] + ".tmp");
        try
        {
            await using (var src = new FileStream(
                input, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous))
            await using (var dst = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
                await src.CopyToAsync(dst, ct);
            Replace(temporary, destination);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // the copy's error counts
            throw;
        }
    }

    // Windows only says "Access to the path is denied." when the delivered file is open or write-protected.
    private static void Replace(string temporary, string destination)
    {
        try
        {
            File.Move(temporary, destination, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(destination))
        {
            throw new IOException(
                (File.GetAttributes(destination) & FileAttributes.ReadOnly) != 0
                    ? $"{destination} can't be replaced because it is write-protected."
                    : $"{destination} can't be replaced, probably because another program such as Excel has it open. " +
                      $"Close it there and run the task again. ({ex.Message})", ex);
        }
    }

    private const string Supported = "[[fileNameInclExt]], [[fileNameExclExt]], [[lastModifiedTimestamp]]";

    /// <summary>
    /// Replaces every supported placeholder in <paramref name="raw"/>. <paramref name="timestampExpanded"/>
    /// tells whether <c>[[lastModifiedTimestamp]]</c> was used. Fails on the renamed <c>[[timestamp]]</c>,
    /// on an unknown placeholder, or on a leftover <c>[[</c> / <c>]]</c> after replacement.
    /// </summary>
    private static bool TryExpandPlaceholders(
        string raw, string inputFileName, DateTime inputLastWrite,
        out string resolved, out bool timestampExpanded, out string? error)
    {
        var unknown = new List<string>();
        var renamed = false;
        var anyTimestamp = false;
        var stamp = inputLastWrite.ToString(TimestampFormat, CultureInfo.InvariantCulture);

        var result = PlaceholderRegex().Replace(raw, m =>
        {
            var name = m.Groups[1].Value;
            if (name.Equals("lastModifiedTimestamp", StringComparison.OrdinalIgnoreCase))
            {
                anyTimestamp = true;
                return stamp;
            }
            if (name.Equals("fileNameInclExt", StringComparison.OrdinalIgnoreCase))
                return inputFileName;
            if (name.Equals("fileNameExclExt", StringComparison.OrdinalIgnoreCase))
                return Path.GetFileNameWithoutExtension(inputFileName);
            if (name.Equals("timestamp", StringComparison.OrdinalIgnoreCase))
                renamed = true;
            else
                unknown.Add(m.Value);
            return m.Value;
        });

        resolved = result;
        timestampExpanded = anyTimestamp;

        if (renamed)
        {
            error = "[[timestamp]] in destinationFileName was renamed to [[lastModifiedTimestamp]]; " +
                    "please update the workflow file.";
            return false;
        }

        if (unknown.Count > 0)
        {
            error = $"Unknown placeholder {string.Join(", ", unknown.Distinct(StringComparer.Ordinal))} " +
                    $"in destinationFileName. Supported: {Supported}.";
            return false;
        }

        if (result.Contains("[[", StringComparison.Ordinal) || result.Contains("]]", StringComparison.Ordinal))
        {
            error = $"Malformed placeholder in destinationFileName: \"{raw}\". " +
                    $"Placeholders have the form [[name]]; supported: {Supported}.";
            return false;
        }

        error = null;
        return true;
    }

    [GeneratedRegex(@"\[\[([^\[\]]*)\]\]")]
    private static partial Regex PlaceholderRegex();
}
