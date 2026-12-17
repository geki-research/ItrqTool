using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;

namespace ItrqTool.Tasks;

/// <summary>
/// File-source task, sibling of <c>StaticFileSource</c>: picks one file from a folder and copies it into
/// the working directory as the <c>output</c> file.
/// <para>
/// Selection: files directly in <c>sourceFolder</c> (no subfolders) whose extension equals
/// <c>extension</c> (case-insensitive; given with or without the dot), sorted by file name
/// (ordinal, case-insensitive) in <c>sortOrder</c> (<c>ascending</c> | <c>descending</c>); the file at
/// 1-based position <c>rank</c> (optional, default 1) is taken. Excel owner files (<c>~$…</c>) and
/// hidden or system files are skipped and named in the result message. A relative <c>sourceFolder</c>
/// is resolved against <c>AppContext.BaseDirectory</c>; an absolute path is used as-is.
/// </para>
/// <para>
/// Output name: the workflow's <c>outputs.output</c> value. <c>[[sourceFileName]]</c> in it (name
/// matched case-insensitively) is replaced by the selected file's name, alone (keep the name) or inside
/// a name (<c>prev_[[sourceFileName]]</c>); the resulting path is reported in
/// <see cref="TaskResult.ProducedOutputPaths"/> so downstream tasks receive it. Without a placeholder
/// the file is renamed to the declared name. An unknown or malformed placeholder fails the task and
/// nothing is written.
/// </para>
/// </summary>
public sealed partial class SelectFileFromFolderSourceTask : IWorkflowTask
{
    private const string SourceFileNamePlaceholder = "sourceFileName";

    public string TaskType => "SelectFileFromFolderSource";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        TaskResult Fail(string text)
        {
            messages.Add(new(MessageSeverity.Error, text, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }

        try
        {
            if (!ctx.OutputPaths.TryGetValue("output", out var declaredPath) || string.IsNullOrEmpty(declaredPath))
                return Fail("Required output missing or empty: output.");

            if (!TryGetRequired(ctx, "sourceFolder", out var rawFolder, out var missing) ||
                !TryGetRequired(ctx, "extension", out var rawExtension, out missing) ||
                !TryGetRequired(ctx, "sortOrder", out var rawSortOrder, out missing))
                return Fail(missing!);

            if (!TryNormaliseExtension(rawExtension, out var extension))
                return Fail($"Invalid extension \"{rawExtension}\": give one file extension, e.g. xlsx or .xlsx.");

            bool descending;
            if (string.Equals(rawSortOrder, "ascending", StringComparison.OrdinalIgnoreCase))
                descending = false;
            else if (string.Equals(rawSortOrder, "descending", StringComparison.OrdinalIgnoreCase))
                descending = true;
            else
                return Fail($"Invalid sortOrder \"{rawSortOrder}\": use ascending or descending.");

            var rank = 1;
            if (ctx.Parameters.TryGetValue("rank", out var rawRank) &&
                (!int.TryParse(rawRank, NumberStyles.None, CultureInfo.InvariantCulture, out rank) || rank < 1))
                return Fail($"Invalid rank \"{rawRank}\": give a whole number of 1 or more (1 = first in sortOrder).");

            var folder = Path.GetFullPath(Path.IsPathRooted(rawFolder)
                ? rawFolder
                : Path.Combine(AppContext.BaseDirectory, rawFolder));
            if (!Directory.Exists(folder))
                return Fail($"Source folder not found: {folder}");

            ct.ThrowIfCancellationRequested();

            var candidates = new List<string>();
            var skipped = new List<string>();
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(path);
                // Manual comparison: the Windows pattern "*.xls" would also match ".xlsx".
                if (!string.Equals(Path.GetExtension(name), extension, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (name.StartsWith("~$", StringComparison.Ordinal) ||
                    (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                {
                    skipped.Add(name);
                    continue;
                }
                candidates.Add(name);
            }

            var sorted = (descending
                    ? candidates.OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase)
                        .ThenByDescending(n => n, StringComparer.Ordinal)
                    : candidates.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(n => n, StringComparer.Ordinal))
                .ToList();
            var order = descending ? "descending" : "ascending";
            var skippedNote = skipped.Count == 0
                ? string.Empty
                : $"; skipped (Excel owner, hidden or system file): {string.Join(", ", skipped.Order(StringComparer.OrdinalIgnoreCase))}";

            if (sorted.Count == 0)
                return Fail($"No *{extension} file in {folder}{skippedNote}.");

            if (rank > sorted.Count)
                return Fail($"rank {rank} requested but only {sorted.Count} *{extension} " +
                            $"file{(sorted.Count == 1 ? "" : "s")} in {folder} ({order} by name: " +
                            $"{string.Join(", ", sorted)}){skippedNote}.");

            var selectedName = sorted[rank - 1];
            ctx.Logger.LogInformation(
                "Selected {File} at rank {Rank} of {Count} *{Extension} files in {Folder} ({Order} by name: {Candidates})",
                selectedName, rank, sorted.Count, extension, folder, order, string.Join(", ", sorted));

            var declaredName = Path.GetFileName(declaredPath);
            if (!TryExpandPlaceholders(declaredName, selectedName, out var outputName, out var expanded, out var error))
                return Fail(error!);

            var outputPath = expanded
                ? Path.Combine(Path.GetDirectoryName(declaredPath)!, outputName)
                : declaredPath;

            ct.ThrowIfCancellationRequested();

            await using (var src = new FileStream(
                Path.Combine(folder, selectedName), FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous))
            await using (var dst = new FileStream(
                outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await src.CopyToAsync(dst, ct);
            }

            messages.Add(new(MessageSeverity.Info,
                $"Selected {selectedName} (rank {rank} of {sorted.Count} *{extension} " +
                $"file{(sorted.Count == 1 ? "" : "s")} in {folder}, {order} by name{skippedNote}) " +
                $"→ {Path.GetFileName(outputPath)}.",
                DateTimeOffset.Now));

            return new TaskResult(Succeeded: true, messages, sw.Elapsed)
            {
                ProducedOutputPaths = expanded
                    ? new Dictionary<string, string> { ["output"] = outputPath }
                    : null,
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    private static bool TryGetRequired(
        TaskExecutionContext ctx, string key, out string value, out string? error)
    {
        if (ctx.Parameters.TryGetValue(key, out var raw) && !string.IsNullOrEmpty(raw))
        {
            value = raw;
            error = null;
            return true;
        }
        value = string.Empty;
        error = $"Required parameter missing or empty: {key}.";
        return false;
    }

    /// <summary>"xlsx" or ".xlsx" → ".xlsx". Rejects wildcards, path characters and multi-part extensions.</summary>
    private static bool TryNormaliseExtension(string raw, out string extension)
    {
        var bare = raw.StartsWith('.') ? raw[1..] : raw;
        extension = "." + bare;
        return bare.Length > 0 &&
               !bare.Contains('.') &&
               bare[^1] != ' ' &&
               bare.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    /// <summary>
    /// Replaces every <c>[[sourceFileName]]</c> in <paramref name="raw"/>. Fails on an unknown
    /// placeholder or on a leftover <c>[[</c> / <c>]]</c> after replacement.
    /// </summary>
    private static bool TryExpandPlaceholders(
        string raw, string sourceFileName,
        out string resolved, out bool expanded, out string? error)
    {
        var unknown = new List<string>();
        var anyExpanded = false;

        var result = PlaceholderRegex().Replace(raw, m =>
        {
            if (string.Equals(m.Groups[1].Value, SourceFileNamePlaceholder, StringComparison.OrdinalIgnoreCase))
            {
                anyExpanded = true;
                return sourceFileName;
            }
            unknown.Add(m.Value);
            return m.Value;
        });

        resolved = result;
        expanded = anyExpanded;

        if (unknown.Count > 0)
        {
            error = $"Unknown placeholder {string.Join(", ", unknown.Distinct(StringComparer.Ordinal))} " +
                    "in the output file name. Supported: [[sourceFileName]].";
            return false;
        }

        if (result.Contains("[[", StringComparison.Ordinal) || result.Contains("]]", StringComparison.Ordinal))
        {
            error = $"Malformed placeholder in the output file name: \"{raw}\". " +
                    "Placeholders have the form [[name]]; supported: [[sourceFileName]].";
            return false;
        }

        error = null;
        return true;
    }

    [GeneratedRegex(@"\[\[([^\[\]]*)\]\]")]
    private static partial Regex PlaceholderRegex();
}
