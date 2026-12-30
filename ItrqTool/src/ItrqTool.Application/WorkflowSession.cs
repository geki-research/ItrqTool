using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;

namespace ItrqTool.Application;

public sealed class WorkflowSession
{
    private readonly ITaskRegistry _taskRegistry;
    private readonly ILogger<WorkflowSession> _logger;
    private readonly WorkflowGraph _graph;
    private readonly IReadOnlyList<TaskNode> _topologicalOrder;
    private readonly List<TaskResult?> _results;
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _recordedOutputPaths = new();
    private readonly TimeProvider _timeProvider;
    private bool _hasExecutedFirstTask;

    // Windows MAX_PATH minus the terminating null; a resolved output path must fit.
    private const int MaxPath = 259;

    public WorkflowDefinition Workflow { get; }
    public WorkflowSessionStatus Status { get; private set; }
    public int CurrentIndex { get; private set; }
    public string WorkingDirectory { get; }

    public WorkflowSession(
        WorkflowDefinition workflow,
        ITaskRegistry taskRegistry,
        string workingDirectory,
        ILogger<WorkflowSession> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(taskRegistry);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(logger);

        Workflow = workflow;
        _taskRegistry = taskRegistry;
        WorkingDirectory = workingDirectory;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;

        _graph = new WorkflowGraph(workflow);
        _topologicalOrder = _graph.GetTopologicalOrder();
        _results = new List<TaskResult?>(new TaskResult?[_topologicalOrder.Count]);

        Status = WorkflowSessionStatus.ReadyToRun;
        CurrentIndex = 0;
    }

    public TaskResult? GetResult(int index)
        => index >= 0 && index < _results.Count ? _results[index] : null;

    public async Task<TaskResult> RunCurrentTaskAsync(CancellationToken ct = default)
    {
        if (Status != WorkflowSessionStatus.ReadyToRun && Status != WorkflowSessionStatus.AwaitingReview)
            throw new InvalidOperationException(
                $"Cannot run a task when session status is '{Status}'.");

        var currentNode = _topologicalOrder[CurrentIndex];

        var task = _taskRegistry.FindTask(currentNode.TaskType);
        if (task is null)
        {
            var notFound = new TaskResult(
                Succeeded: false,
                Messages: new[] { new TaskMessage(
                    MessageSeverity.Error,
                    $"No task registered for type '{currentNode.TaskType}'",
                    DateTimeOffset.Now) },
                Duration: TimeSpan.Zero);
            _results[CurrentIndex] = notFound;
            Status = WorkflowSessionStatus.Failed;
            return notFound;
        }

        Status = WorkflowSessionStatus.Running;

        if (!_hasExecutedFirstTask)
        {
            try
            {
                if (Directory.Exists(WorkingDirectory))
                {
                    foreach (var file in Directory.EnumerateFiles(WorkingDirectory))
                        File.Delete(file);
                    foreach (var dir in Directory.EnumerateDirectories(WorkingDirectory))
                        Directory.Delete(dir, recursive: true);
                }
                else
                {
                    Directory.CreateDirectory(WorkingDirectory);
                }
                _hasExecutedFirstTask = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to prepare working directory '{Path}'",
                                 WorkingDirectory);
                var prepFailure = new TaskResult(
                    Succeeded: false,
                    Messages: new[] { new TaskMessage(
                        MessageSeverity.Error,
                        $"Failed to prepare working directory: {ex.Message} If a file in it is open in another " +
                        "program, e.g. Excel, close it there and run the task again.",
                        DateTimeOffset.Now) },
                    Duration: TimeSpan.Zero);
                _results[CurrentIndex] = prepFailure;
                Status = WorkflowSessionStatus.ReadyToRun;   // no task has run yet, so the user can simply try again
                return prepFailure;
            }
        }

        var inputPaths = new Dictionary<string, string>();
        foreach (var (localKey, outputRef) in currentNode.Inputs)
        {
            if (_recordedOutputPaths.TryGetValue(outputRef.TaskId, out var upstreamOutputs) &&
                upstreamOutputs.TryGetValue(outputRef.OutputKey, out var resolvedPath))
            {
                inputPaths[localKey] = resolvedPath;
            }
        }

        // Output names may hold placeholders ([[runTimestamp]], [[taskId.outputKey:fileNameInclExt]], …);
        // the graph checked them at load time, so every referenced upstream output is recorded by now.
        var runTime = _timeProvider.GetLocalNow();
        var taken = TakenOutputPaths(currentNode.Id);
        var outputPaths = new Dictionary<string, string>();
        foreach (var (localKey, fileName) in currentNode.OutputFileNames)
        {
            string? nameError = null;
            string path = string.Empty;
            try
            {
                var resolvedName = OutputNamePlaceholders.Resolve(fileName, RecordedPathOf, runTime);
                path = Path.Combine(WorkingDirectory, resolvedName);
                if (OutputNamePlaceholders.DescribeInvalidFileName(resolvedName) is { } invalid)
                    nameError = $"Output '{localKey}': {invalid}";
                else if (DescribeClash(currentNode.Id, path, taken, outputPaths.Values) is { } clash)
                    nameError = clash;
                else if (Path.GetFullPath(path).Length > MaxPath)
                    nameError = $"Output '{localKey}' would be written to '{path}', which is longer than {MaxPath} " +
                                "characters; shorten the output name or the names it is built from.";
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                nameError = $"Output '{localKey}' name \"{fileName}\" cannot be filled in: {ex.Message}";
            }

            if (nameError is not null)
            {
                _logger.LogError("Task '{TaskId}': {Error}", currentNode.Id, nameError);
                var nameFailure = new TaskResult(
                    Succeeded: false,
                    Messages: new[] { new TaskMessage(MessageSeverity.Error, nameError, DateTimeOffset.Now) },
                    Duration: TimeSpan.Zero);
                _results[CurrentIndex] = nameFailure;
                Status = WorkflowSessionStatus.Failed;
                return nameFailure;
            }
            outputPaths[localKey] = path;
        }

        _recordedOutputPaths[currentNode.Id] = outputPaths;

        var context = new TaskExecutionContext(
            TaskId: currentNode.Id,
            InputPaths: inputPaths,
            OutputPaths: outputPaths,
            Logger: _logger,
            WorkingDirectory: WorkingDirectory)
        {
            Parameters = currentNode.Parameters,
            TakenOutputPaths = taken,
        };

        var sw = Stopwatch.StartNew();

        try
        {
            var result = await task.ExecuteAsync(context, ct);
            sw.Stop();

            _results[CurrentIndex] = result;

            if (!result.Succeeded)
            {
                Status = WorkflowSessionStatus.Failed;
                return result;
            }

            var produced = result.ProducedOutputPaths ?? new Dictionary<string, string>();
            var error = (produced.Count > 0
                            ? DescribeInvalidProducedPath(currentNode, produced)
                              ?? DescribeProducedClash(currentNode, outputPaths, produced, taken)
                            : null)
                        ?? DescribeUnfilledTaskPlaceholder(currentNode, outputPaths, produced);
            if (error is not null)
            {
                _logger.LogError("Task '{TaskId}' left an invalid output path: {Error}", currentNode.Id, error);
                var rejected = result with
                {
                    Succeeded = false,
                    Messages = [.. result.Messages,
                        new TaskMessage(MessageSeverity.Error, error, DateTimeOffset.Now)],
                    ProducedOutputPaths = null,
                };
                _results[CurrentIndex] = rejected;
                Status = WorkflowSessionStatus.Failed;
                return rejected;
            }

            if (produced.Count > 0)
            {
                var recorded = new Dictionary<string, string>(outputPaths);
                foreach (var (key, path) in produced)
                    recorded[key] = Path.GetFullPath(path);
                _recordedOutputPaths[currentNode.Id] = recorded;
            }

            CurrentIndex++;
            Status = CurrentIndex == _topologicalOrder.Count
                ? WorkflowSessionStatus.Completed
                : WorkflowSessionStatus.AwaitingReview;

            return result;
        }
        catch (OperationCanceledException)
        {
            Status = WorkflowSessionStatus.ReadyToRun;
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogError(ex, "Task '{TaskId}' threw an unhandled exception", currentNode.Id);
            var failed = new TaskResult(
                Succeeded: false,
                Messages: new[] { new TaskMessage(
                    MessageSeverity.Error, ex.Message, DateTimeOffset.Now) },
                Duration: sw.Elapsed);
            _results[CurrentIndex] = failed;
            Status = WorkflowSessionStatus.Failed;
            return failed;
        }
    }

    /// <summary>The files of the tasks that ran before <paramref name="taskId"/>: full path → task id.</summary>
    private Dictionary<string, string> TakenOutputPaths(string taskId)
    {
        var taken = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (otherTask, outputs) in _recordedOutputPaths)
        {
            if (otherTask == taskId) continue;
            foreach (var path in outputs.Values)
                taken[Path.GetFullPath(path)] = otherTask;
        }
        return taken;
    }

    /// <summary>
    /// Null unless <paramref name="path"/> is the file of an earlier task or of another output of this one
    /// (<paramref name="ownPaths"/>); otherwise the message naming both tasks and the file.
    /// </summary>
    private static string? DescribeClash(
        string taskId, string path, IReadOnlyDictionary<string, string> taken, IEnumerable<string> ownPaths)
    {
        var full = Path.GetFullPath(path);
        if (taken.TryGetValue(full, out var otherTask))
            return OutputNamePlaceholders.DescribeClash(Path.GetFileName(path), taskId, otherTask);
        return ownPaths.Any(own => string.Equals(Path.GetFullPath(own), full, StringComparison.OrdinalIgnoreCase))
            ? OutputNamePlaceholders.DescribeClash(Path.GetFileName(path), taskId, taskId)
            : null;
    }

    /// <summary>
    /// The same check for the paths a task reported. The file is already written then, so a task that picks a name
    /// itself checks <see cref="TaskExecutionContext.TakenOutputPaths"/> first; this one catches a task that did not.
    /// </summary>
    private static string? DescribeProducedClash(
        TaskNode node,
        IReadOnlyDictionary<string, string> outputPaths,
        IReadOnlyDictionary<string, string> produced,
        IReadOnlyDictionary<string, string> taken)
    {
        foreach (var (key, path) in produced)
        {
            var others = outputPaths.Keys.Where(k => k != key).Select(k => produced.GetValueOrDefault(k, outputPaths[k]));
            if (DescribeClash(node.Id, path, taken, others) is { } clash)
                return clash;
        }
        return null;
    }

    private string? RecordedPathOf(TaskOutputRef reference) =>
        _recordedOutputPaths.TryGetValue(reference.TaskId, out var outputs) &&
        outputs.TryGetValue(reference.OutputKey, out var path)
            ? path
            : null;

    /// <summary>
    /// Null unless a declared output name still holds a task file-name placeholder
    /// (<c>[[fileNameInclExt]]</c> / <c>[[fileNameExclExt]]</c>) that the task did not fill in, i.e. did not
    /// report a produced path for; otherwise the reason.
    /// </summary>
    private static string? DescribeUnfilledTaskPlaceholder(
        TaskNode node,
        IReadOnlyDictionary<string, string> outputPaths,
        IReadOnlyDictionary<string, string> produced)
    {
        foreach (var (key, path) in outputPaths)
        {
            if (produced.ContainsKey(key))
                continue;
            var unfilled = OutputNamePlaceholders.TaskFileNamePlaceholders(Path.GetFileName(path));
            if (unfilled.Count > 0)
                return $"Task '{node.Id}' does not fill in {string.Join(", ", unfilled)} in output '{key}'. " +
                       "Only tasks that pick their own file do; to name an output after an upstream file, " +
                       "use [[taskId.outputKey:fileNameInclExt]] or [[taskId.outputKey:fileNameExclExt]].";
        }
        return null;
    }

    /// <summary>
    /// Null when every reported path names a declared output key and lies directly in the working
    /// directory; otherwise the reason, for the task's result panel.
    /// </summary>
    private string? DescribeInvalidProducedPath(
        TaskNode node, IReadOnlyDictionary<string, string> produced)
    {
        var workingDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(WorkingDirectory));

        foreach (var (key, path) in produced)
        {
            if (!node.OutputFileNames.ContainsKey(key))
                return $"Task '{node.Id}' reported a path for output '{key}', which the workflow does not declare.";

            if (string.IsNullOrWhiteSpace(path))
                return $"Task '{node.Id}' reported an empty path for output '{key}'.";

            var full = Path.GetFullPath(path);
            var parent = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(Path.GetFileName(full)) || parent is null ||
                !string.Equals(Path.TrimEndingDirectorySeparator(parent), workingDirectory,
                               StringComparison.OrdinalIgnoreCase))
                return $"Task '{node.Id}' reported output '{key}' at '{full}', " +
                       $"which is not a file directly in the working directory '{workingDirectory}'.";
        }

        return null;
    }
}
