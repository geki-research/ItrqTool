using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;

namespace ItrqTool.Infrastructure;

public sealed class JsonWorkflowLoader : IWorkflowLoader
{
    // Deepest session artifact under a workflow's working directory is a flat
    // file; longest in-repo output name is "control-level-question-diff.html"
    // (32 chars), so 60 is safe headroom for a child file name plus separator.
    private const int MaxPath = 259;
    private const int ChildBudget = 60;

    private readonly string _workflowsDirectoryPath;
    private readonly string _workflowDataRoot;
    private readonly ILogger<JsonWorkflowLoader> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public JsonWorkflowLoader(
        string workflowsDirectoryPath,
        string workflowDataRoot,
        ILogger<JsonWorkflowLoader> logger)
    {
        ArgumentNullException.ThrowIfNull(workflowsDirectoryPath);
        ArgumentNullException.ThrowIfNull(workflowDataRoot);
        ArgumentNullException.ThrowIfNull(logger);
        if (string.IsNullOrWhiteSpace(workflowsDirectoryPath))
            throw new ArgumentException(
                "Path cannot be empty or whitespace.", nameof(workflowsDirectoryPath));
        if (string.IsNullOrWhiteSpace(workflowDataRoot))
            throw new ArgumentException(
                "Path cannot be empty or whitespace.", nameof(workflowDataRoot));

        _workflowsDirectoryPath = workflowsDirectoryPath;
        _workflowDataRoot = workflowDataRoot;
        _logger = logger;
    }

    public WorkflowLoadResult LoadAll()
    {
        if (!Directory.Exists(_workflowsDirectoryPath))
            throw new DirectoryNotFoundException(
                $"Workflow directory not found: '{_workflowsDirectoryPath}'.");

        var workflows = new List<WorkflowDefinition>();
        var failures = new List<WorkflowLoadFailure>();
        // Windows folder names ignore case, so identities do too: both workflows would use one working folder.
        var loadedFrom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Also the workflows with an error of their own: results of an earlier run may still be in their folder.
        var allIdentities = new List<(string FilePath, IReadOnlyList<string> Segments)>();

        var files = Directory
            .GetFiles(_workflowsDirectoryPath, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .ToList();

        foreach (var filePath in files)
        {
            try
            {
                string text;
                try
                {
                    text = JsonTextFile.Read(filePath);
                }
                catch (NotUtf8Exception)
                {
                    // Not loaded, but its folder still counts. Latin-1 has the umlauts of the Windows code page.
                    if (TryReadIdentity(File.ReadAllText(filePath, System.Text.Encoding.Latin1)) is { } unreadable)
                        allIdentities.Add((filePath, unreadable));
                    throw;
                }
                if (TryReadIdentity(text) is { } segments)
                    allIdentities.Add((filePath, segments));
                var definition = ParseText(text, filePath);
                _ = new WorkflowGraph(definition);
                ValidateResolvedPathLength(definition, _workflowDataRoot);

                if (!loadedFrom.TryAdd(definition.IdentityKey, filePath))
                {
                    failures.Add(new WorkflowLoadFailure(
                        filePath,
                        $"Duplicate workflow identity '{definition.HierarchicalPath}' / '{definition.Name}' " +
                        $"(already defined by '{Path.GetFileName(loadedFrom[definition.IdentityKey])}'); each " +
                        "(hierarchicalPath, name) must be unique; upper and lower case count as equal, because both " +
                        "workflows would use the same working folder."));
                    continue;
                }

                workflows.Add(definition);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load workflow from '{FilePath}'.", filePath);
                failures.Add(new WorkflowLoadFailure(filePath, ex.Message));
            }
        }

        RejectFoldersThatContainOthers(workflows, failures, allIdentities);

        return new WorkflowLoadResult(workflows, failures);
    }

    // The first task of a run empties the workflow's working folder, subfolders included. A workflow whose folder
    // contains another one's (path "A", name "B" and path "A:B", name "C") would delete the results in there. Only the
    // outer one is refused: the inner ones harm nobody.
    private void RejectFoldersThatContainOthers(
        List<WorkflowDefinition> workflows,
        List<WorkflowLoadFailure> failures,
        IReadOnlyList<(string FilePath, IReadOnlyList<string> Segments)> allIdentities)
    {
        foreach (var outer in workflows.ToList())
        {
            var folder = outer.IdentitySegments;
            var inside = allIdentities
                .Where(other => other.Segments.Count > folder.Count &&
                                other.Segments.Take(folder.Count).SequenceEqual(folder, StringComparer.OrdinalIgnoreCase))
                .Select(other => $"'{other.Segments[^1]}' ({Path.GetFileName(other.FilePath)})")
                .ToList();
            if (inside.Count == 0)
                continue;

            var message =
                $"The working folder '{string.Join('\\', folder)}' of this workflow contains the folder of " +
                $"{string.Join(", ", inside)}. Running this workflow would delete the results in there, so it is not " +
                "loaded. Change its hierarchicalPath or name.";
            _logger.LogWarning("Workflow '{FilePath}' is not loaded: {Reason}", outer.SourceFilePath, message);
            workflows.Remove(outer);
            failures.Add(new WorkflowLoadFailure(outer.SourceFilePath!, message));
        }

        failures.Sort((a, b) => string.CompareOrdinal(Path.GetFileName(a.FilePath), Path.GetFileName(b.FilePath)));
    }

    public string? Check(string text, string filePath)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            var definition = ParseText(text, filePath);
            _ = new WorkflowGraph(definition);
            ValidateResolvedPathLength(definition, _workflowDataRoot);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    // Path and name alone, so that a mistake elsewhere in the file doesn't hide them. Null when they are missing or
    // unusable, or when the text is no valid JSON.
    private static IReadOnlyList<string>? TryReadIdentity(string json)
    {
        try
        {
            var dto = JsonSerializer.Deserialize<IdentityDto>(json, JsonOptions);
            if (string.IsNullOrEmpty(dto?.HierarchicalPath) || string.IsNullOrEmpty(dto.Name))
                return null;
            return [.. dto.HierarchicalPath.Split(':'), dto.Name];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static WorkflowDefinition ParseText(string json, string filePath)
    {
        var dto = JsonSerializer.Deserialize<WorkflowDto>(json, JsonOptions)
            ?? throw new ArgumentException("JSON deserialized to null.");
        RejectUnknownFields("The workflow", dto.Unknown, "hierarchicalPath, name, group, tasks");

        if (string.IsNullOrEmpty(dto.HierarchicalPath))
        {
            if (!string.IsNullOrEmpty(dto.Id))
                throw new ArgumentException(
                    "Workflow field 'id' was renamed to 'hierarchicalPath'; please update this file.");
            throw new ArgumentException("Workflow 'hierarchicalPath' is required.");
        }
        ValidateIdSegments(dto.HierarchicalPath);
        if (string.IsNullOrEmpty(dto.Name))
            throw new ArgumentException("Workflow 'name' is required.");
        ValidateNameSegment(dto.Name);
        if (dto.Tasks is null)
            throw new ArgumentException("Workflow 'tasks' is required.");

        var nodes = new List<TaskNode>(dto.Tasks.Count);
        foreach (var (taskDto, position) in dto.Tasks.Select((t, i) => (t, i + 1)))
        {
            if (taskDto is null)
                throw new ArgumentException($"Task number {position} in 'tasks' is null.");
            if (string.IsNullOrEmpty(taskDto.Id))
                throw new ArgumentException($"Task 'id' is required (task number {position}).");
            RejectUnknownFields($"Task '{taskDto.Id}'", taskDto.Unknown, "id, type, inputs, outputs, parameters");
            if (string.IsNullOrEmpty(taskDto.Type))
                throw new ArgumentException($"Task '{taskDto.Id}' 'type' is required.");
            if (taskDto.Inputs is null)
                throw new ArgumentException($"Task '{taskDto.Id}' 'inputs' is required.");
            if (taskDto.Outputs is null)
                throw new ArgumentException($"Task '{taskDto.Id}' 'outputs' is required.");

            var inputs = new Dictionary<string, TaskOutputRef>();
            foreach (var (localKey, reference) in taskDto.Inputs)
            {
                if (reference is null)
                    throw new ArgumentException(
                        $"Task '{taskDto.Id}' input '{localKey}' is null: expected 'taskId.outputKey'.");
                var dot = reference.IndexOf('.');
                if (dot <= 0 || dot == reference.Length - 1)
                    throw new ArgumentException(
                        $"Malformed input reference '{reference}' for key '{localKey}': " +
                        "expected 'taskId.outputKey'.");
                inputs[localKey] = new TaskOutputRef(reference[..dot], reference[(dot + 1)..]);
            }

            if (taskDto.Outputs.FirstOrDefault(o => o.Value is null) is { Key: { } nullOutput })
                throw new ArgumentException($"Task '{taskDto.Id}' output '{nullOutput}' is null: expected a file name.");

            if (taskDto.Parameters?.Keys.GroupBy(k => k, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault(g => g.Count() > 1) is { } sameParameter)
                throw new ArgumentException(
                    $"Task '{taskDto.Id}' has the parameters {string.Join(" and ", sameParameter.Select(k => $"'{k}'"))}, " +
                    "which count as the same one, because upper and lower case make no difference. Keep one of them.");

            IReadOnlyDictionary<string, string> parameters = taskDto.Parameters is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : taskDto.Parameters.ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value ?? string.Empty,
                    StringComparer.OrdinalIgnoreCase);

            nodes.Add(new TaskNode(
                taskDto.Id,
                taskDto.Type,
                inputs,
                taskDto.Outputs.ToDictionary(o => o.Key, o => o.Value!))
            {
                Parameters = parameters
            });
        }

        var effectiveGroup = dto.Group ?? DeriveGroup(dto.HierarchicalPath);
        return new WorkflowDefinition(dto.HierarchicalPath, dto.Name, effectiveGroup, nodes)
        {
            SourceFilePath = filePath
        };
    }

    // A misspelt field would be dropped without a word, e.g. a whole block of parameters.
    private static void RejectUnknownFields(string where, Dictionary<string, JsonElement>? unknown, string known)
    {
        if (unknown is { Count: > 0 })
            throw new ArgumentException(
                $"{where} has {(unknown.Count == 1 ? "a field" : "fields")} that ItrqTool doesn't know: " +
                $"{string.Join(", ", unknown.Keys.Select(k => $"'{k}'"))}. Known are: {known}.");
    }

    private const string EmptySegment = "is an empty segment";

    private static void ValidateIdSegments(string id)
    {
        foreach (var segment in id.Split(':'))
        {
            var violation = FileNameRule.DescribeViolation(segment, EmptySegment);
            if (violation is not null)
                throw new ArgumentException(
                    $"Workflow hierarchicalPath '{id}' segment '{segment}' {violation}.");
        }
    }

    private static void ValidateNameSegment(string name)
    {
        var violation = FileNameRule.DescribeViolation(name, EmptySegment);
        if (violation is not null)
            throw new ArgumentException($"Workflow name '{name}' {violation}.");
    }

    private static void ValidateResolvedPathLength(WorkflowDefinition definition, string workflowDataRoot)
    {
        var joined = string.Join('\\', definition.IdentitySegments);
        var workingDirectoryPathLength = workflowDataRoot.Length + 1 + joined.Length + 1;
        if (workingDirectoryPathLength + ChildBudget > MaxPath)
            throw new ArgumentException(
                $"Resolved working-directory path is too long ({workingDirectoryPathLength} chars, " +
                $"limit {MaxPath - ChildBudget}); shorten the hierarchicalPath/name.");
    }

    private static string? DeriveGroup(string id)
        => id.Contains(':') ? id : null;

    // ── Private DTOs — not part of the public API ──────────────────────────────
    // Explicit public constructors are required so System.Text.Json can
    // instantiate these types via reflection.

    private sealed class WorkflowDto
    {
        public WorkflowDto() { }
        public string? HierarchicalPath { get; set; }

        // Legacy field name, retained only to detect un-migrated files and
        // surface a targeted rename message instead of a generic "required" error.
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Group { get; set; }
        public List<TaskDto?>? Tasks { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; set; }
    }

    private sealed class IdentityDto
    {
        public IdentityDto() { }
        public string? HierarchicalPath { get; set; }
        public string? Name { get; set; }
    }

    private sealed class TaskDto
    {
        public TaskDto() { }
        public string? Id { get; set; }
        public string? Type { get; set; }
        public Dictionary<string, string?>? Inputs { get; set; }
        public Dictionary<string, string?>? Outputs { get; set; }
        public Dictionary<string, string?>? Parameters { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; set; }
    }
}
