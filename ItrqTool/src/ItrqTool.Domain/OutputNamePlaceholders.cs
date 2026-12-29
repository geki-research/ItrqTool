using System.Globalization;
using System.Text.RegularExpressions;

namespace ItrqTool.Domain;

/// <summary>What a placeholder in a task's output file name stands for.</summary>
public enum OutputNamePlaceholderKind
{
    /// <summary><c>[[runTimestamp]]</c>: local time the task starts, filled in by the session.</summary>
    RunTimestamp,

    /// <summary><c>[[taskId.outputKey:fileNameInclExt|fileNameExclExt]]</c>: an upstream output's file name, filled in by the session.</summary>
    UpstreamFileName,

    /// <summary><c>[[fileNameInclExt]]</c> / <c>[[fileNameExclExt]]</c>: the file the task picks itself, filled in by the task.</summary>
    TaskFileName,
}

/// <param name="Text">The placeholder as written, brackets included.</param>
/// <param name="Reference">The referenced upstream output; set for <see cref="OutputNamePlaceholderKind.UpstreamFileName"/> only.</param>
/// <param name="IncludeExtension">For the file-name kinds: <c>fileNameInclExt</c> (true) or <c>fileNameExclExt</c> (false).</param>
public sealed record OutputNamePlaceholder(
    string Text,
    OutputNamePlaceholderKind Kind,
    TaskOutputRef? Reference,
    bool IncludeExtension);

/// <summary>
/// The placeholder grammar of output file names (the values of a workflow node's <c>outputs</c>).
/// Placeholders have the form <c>[[name]]</c>; names and parts are matched case-insensitively.
/// The workflow graph checks them at load time; <c>WorkflowSession</c> fills in the session kinds
/// before a task runs; a task that picks its own file (e.g. <c>SelectFileFromFolderSource</c>) fills in
/// <see cref="OutputNamePlaceholderKind.TaskFileName"/> via <see cref="FillTaskFileName"/>.
/// </summary>
public static partial class OutputNamePlaceholders
{
    public const string RunTimestampFormat = "yyyyMMdd-HHmmss";

    private const string RunTimestampName = "runTimestamp";
    private const string FileNameInclExt = "fileNameInclExt";
    private const string FileNameExclExt = "fileNameExclExt";

    public const string Supported =
        "[[runTimestamp]], [[taskId.outputKey:fileNameInclExt]], [[taskId.outputKey:fileNameExclExt]]; " +
        "on tasks that pick their own file also [[fileNameInclExt]], [[fileNameExclExt]]";

    /// <summary>
    /// Parses every placeholder in <paramref name="outputName"/>. False, with the reason in
    /// <paramref name="error"/>, on an unknown name or part, a malformed reference, or a leftover
    /// <c>[[</c> / <c>]]</c>.
    /// </summary>
    public static bool TryParse(
        string outputName,
        out IReadOnlyList<OutputNamePlaceholder> placeholders,
        out string? error)
    {
        var found = new List<OutputNamePlaceholder>();
        placeholders = found;

        foreach (Match m in PlaceholderRegex().Matches(outputName))
        {
            var placeholder = ParseOne(m.Value, m.Groups[1].Value, out error);
            if (placeholder is null)
                return false;
            found.Add(placeholder);
        }

        var rest = PlaceholderRegex().Replace(outputName, string.Empty);
        if (rest.Contains("[[", StringComparison.Ordinal) || rest.Contains("]]", StringComparison.Ordinal))
        {
            error = $"malformed placeholder in \"{outputName}\". Placeholders have the form [[name]]; supported: {Supported}.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Fills in the session kinds; <see cref="OutputNamePlaceholderKind.TaskFileName"/> placeholders are
    /// left as written. <paramref name="recordedPath"/> returns the recorded path of an upstream output.
    /// </summary>
    /// <exception cref="ArgumentException">The name does not parse (the graph rejects such workflows at load time).</exception>
    /// <exception cref="InvalidOperationException">A referenced upstream output has no recorded path.</exception>
    public static string Resolve(
        string outputName,
        Func<TaskOutputRef, string?> recordedPath,
        DateTimeOffset localRunTime)
    {
        if (!TryParse(outputName, out _, out var error))
            throw new ArgumentException($"Output name \"{outputName}\": {error}", nameof(outputName));

        return PlaceholderRegex().Replace(outputName, m =>
        {
            var placeholder = ParseOne(m.Value, m.Groups[1].Value, out _)!;
            switch (placeholder.Kind)
            {
                case OutputNamePlaceholderKind.RunTimestamp:
                    return localRunTime.ToString(RunTimestampFormat, CultureInfo.InvariantCulture);

                case OutputNamePlaceholderKind.UpstreamFileName:
                    var reference = placeholder.Reference!;
                    var path = recordedPath(reference) ?? throw new InvalidOperationException(
                        $"{placeholder.Text} refers to output '{reference.OutputKey}' of task '{reference.TaskId}', which has not run yet.");
                    return FileNamePart(path, placeholder.IncludeExtension);

                default:
                    return m.Value;
            }
        });
    }

    /// <summary>
    /// Null when <paramref name="outputName"/> is a plain file name (a placeholder counts as ordinary text, because it is
    /// replaced by a file name or a time); otherwise the reason. Outputs lie directly in the workflow's working folder.
    /// </summary>
    public static string? DescribeInvalidFileName(string outputName)
    {
        var violation = FileNameRule.DescribeViolation(PlaceholderRegex().Replace(outputName, "x"));
        return violation is null
            ? null
            : $"the file name \"{outputName}\" {violation}. An output is a plain file name in the workflow's working " +
              "folder; to put a file elsewhere, add a StaticFileSink task.";
    }

    /// <summary>
    /// The message for two outputs of one run with the same file name (upper and lower case count as equal).
    /// <paramref name="taskPicksFile"/>: the task fills in <c>[[fileNameExclExt]]</c>, so the advice can use it.
    /// </summary>
    public static string DescribeClash(string fileName, string taskId, string otherTaskId, bool taskPicksFile = false) =>
        (taskId == otherTaskId
            ? $"Two outputs of task '{taskId}' have the file name \"{fileName}\"; one would replace the other. "
            : $"Task '{taskId}' would write \"{fileName}\", but task '{otherTaskId}' already uses this file name; " +
              "its file would be replaced. ") +
        "Give each output its own name in the workflow file, for example by adding text before or after a placeholder" +
        (taskPicksFile ? ": [[fileNameExclExt]]_prev.xlsx." : ".");

    /// <summary>The <see cref="OutputNamePlaceholderKind.TaskFileName"/> placeholders still in <paramref name="name"/>.</summary>
    public static IReadOnlyList<string> TaskFileNamePlaceholders(string name) =>
        TryParse(name, out var placeholders, out _)
            ? placeholders.Where(p => p.Kind == OutputNamePlaceholderKind.TaskFileName)
                .Select(p => p.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    /// <summary>
    /// For a task that picks its own file: replaces <c>[[fileNameInclExt]]</c> / <c>[[fileNameExclExt]]</c>
    /// in <paramref name="name"/> with <paramref name="pickedFileName"/> (with / without extension).
    /// Other text, including any other <c>[[…]]</c>, is left as it is; the caller rejects leftovers.
    /// </summary>
    public static string FillTaskFileName(string name, string pickedFileName, out bool filled)
    {
        var any = false;
        var result = PlaceholderRegex().Replace(name, m =>
        {
            var placeholder = ParseOne(m.Value, m.Groups[1].Value, out _);
            if (placeholder?.Kind != OutputNamePlaceholderKind.TaskFileName)
                return m.Value;
            any = true;
            return FileNamePart(pickedFileName, placeholder.IncludeExtension);
        });
        filled = any;
        return result;
    }

    private static string FileNamePart(string path, bool includeExtension) =>
        includeExtension ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);

    private static OutputNamePlaceholder? ParseOne(string text, string content, out string? error)
    {
        error = null;

        if (content.Equals(RunTimestampName, StringComparison.OrdinalIgnoreCase))
            return new(text, OutputNamePlaceholderKind.RunTimestamp, null, false);

        if (TryPart(content, out var bareInclExt))
            return new(text, OutputNamePlaceholderKind.TaskFileName, null, bareInclExt);

        var colon = content.LastIndexOf(':');
        if (colon < 0)
        {
            error = $"unknown placeholder {text}. Supported: {Supported}.";
            return null;
        }

        var reference = content[..colon];
        var part = content[(colon + 1)..];
        if (!TryPart(part, out var inclExt))
        {
            error = $"unknown file-name part '{part}' in {text}; use fileNameInclExt or fileNameExclExt.";
            return null;
        }

        var dot = reference.IndexOf('.');
        if (dot <= 0 || dot == reference.Length - 1)
        {
            error = $"malformed reference '{reference}' in {text}: expected 'taskId.outputKey'.";
            return null;
        }

        return new(text, OutputNamePlaceholderKind.UpstreamFileName,
            new TaskOutputRef(reference[..dot], reference[(dot + 1)..]), inclExt);
    }

    private static bool TryPart(string part, out bool includeExtension)
    {
        includeExtension = part.Equals(FileNameInclExt, StringComparison.OrdinalIgnoreCase);
        return includeExtension || part.Equals(FileNameExclExt, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"\[\[([^\[\]]*)\]\]")]
    private static partial Regex PlaceholderRegex();
}
