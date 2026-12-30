namespace ItrqTool.Domain;

public sealed class WorkflowGraph
{
    private readonly IReadOnlyList<TaskNode> _topologicalOrder;

    public WorkflowGraph(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _topologicalOrder = BuildAndValidate(definition);
    }

    public IReadOnlyList<TaskNode> GetTopologicalOrder() => _topologicalOrder;

    private static IReadOnlyList<TaskNode> BuildAndValidate(WorkflowDefinition definition)
    {
        if (definition.Nodes.GroupBy(n => n.Id).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            throw new WorkflowDefinitionException(
                $"{repeated.Count()} tasks have the id '{repeated.Key}'. Give each task its own id.");

        var nodeById = definition.Nodes.ToDictionary(n => n.Id);

        // a. Missing-input validation
        foreach (var node in definition.Nodes)
        {
            foreach (var (inputKey, outputRef) in node.Inputs)
            {
                if (!nodeById.TryGetValue(outputRef.TaskId, out var upstream))
                    throw new WorkflowDefinitionException(
                        $"Task '{node.Id}' input '{inputKey}' references unknown upstream task '{outputRef.TaskId}'.");

                if (!upstream.OutputFileNames.ContainsKey(outputRef.OutputKey))
                    throw new WorkflowDefinitionException(
                        $"Task '{node.Id}' input '{inputKey}' references unknown output key '{outputRef.OutputKey}' on upstream task '{outputRef.TaskId}'.");
            }
        }

        // b. Kahn's algorithm — cycle detection and topological order. Of the tasks that are ready, the one
        // listed first in the file runs next, so a file whose order respects its inputs runs as written.
        var inDegree = definition.Nodes.ToDictionary(n => n.Id, _ => 0);
        var downstream = definition.Nodes.ToDictionary(n => n.Id, _ => new List<string>());

        foreach (var node in definition.Nodes)
        {
            foreach (var upstreamId in node.Inputs.Values.Select(r => r.TaskId).Distinct())
            {
                inDegree[node.Id]++;
                downstream[upstreamId].Add(node.Id);
            }
        }

        var filePosition = definition.Nodes
            .Select((n, index) => (n.Id, index))
            .ToDictionary(x => x.Id, x => x.index);
        var ready = new PriorityQueue<string, int>(
            definition.Nodes.Where(n => inDegree[n.Id] == 0).Select(n => (n.Id, filePosition[n.Id])));

        var order = new List<TaskNode>(definition.Nodes.Count);
        while (ready.Count > 0)
        {
            var id = ready.Dequeue();
            order.Add(nodeById[id]);
            foreach (var downId in downstream[id])
            {
                if (--inDegree[downId] == 0)
                    ready.Enqueue(downId, filePosition[downId]);
            }
        }

        if (order.Count != definition.Nodes.Count)
        {
            var cycleNode = definition.Nodes.First(n => inDegree[n.Id] > 0);
            throw new WorkflowDefinitionException(
                $"Workflow contains a cycle involving node '{cycleNode.Id}'.");
        }

        ValidateOutputNamePlaceholders(order, nodeById);
        ValidateOutputNames(definition.Nodes);

        return order;
    }

    /// <summary>
    /// d. Output names: each is a plain file name, and no two outputs have the same fixed name, because all outputs of a
    /// run lie in one folder. Names with a placeholder are only known during the run; the session compares those.
    /// </summary>
    private static void ValidateOutputNames(IReadOnlyList<TaskNode> nodes)
    {
        var fixedNames = new Dictionary<string, (string TaskId, string OutputKey)>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
        {
            foreach (var (outputKey, outputName) in node.OutputFileNames)
            {
                var where = $"Task '{node.Id}' output '{outputKey}'";

                if (OutputNamePlaceholders.DescribeInvalidFileName(outputName) is { } invalid)
                    throw new WorkflowDefinitionException($"{where}: {invalid}");

                if (OutputNamePlaceholders.TryParse(outputName, out var placeholders, out _) && placeholders.Count > 0)
                    continue;

                if (!fixedNames.TryAdd(outputName, (node.Id, outputKey)))
                {
                    var (otherTask, otherKey) = fixedNames[outputName];
                    throw new WorkflowDefinitionException(
                        $"{where} has the file name \"{outputName}\", which task '{otherTask}' output '{otherKey}' already " +
                        "uses; one file would replace the other. Give each output its own name (upper and lower case " +
                        "count as equal).");
                }
            }
        }
    }

    /// <summary>
    /// c. Output-name placeholders: every placeholder parses, and every upstream reference names an
    /// existing output of an ancestor — only an ancestor is sure to have run when the node runs.
    /// </summary>
    private static void ValidateOutputNamePlaceholders(
        IReadOnlyList<TaskNode> order, IReadOnlyDictionary<string, TaskNode> nodeById)
    {
        var ancestors = new Dictionary<string, HashSet<string>>();
        foreach (var node in order)
        {
            var set = new HashSet<string>();
            foreach (var upstreamId in node.Inputs.Values.Select(r => r.TaskId))
            {
                set.Add(upstreamId);
                set.UnionWith(ancestors[upstreamId]);
            }
            ancestors[node.Id] = set;
        }

        foreach (var node in order)
        {
            foreach (var (outputKey, outputName) in node.OutputFileNames)
            {
                var where = $"Task '{node.Id}' output '{outputKey}'";

                if (!OutputNamePlaceholders.TryParse(outputName, out var placeholders, out var error))
                    throw new WorkflowDefinitionException($"{where}: {error}");

                foreach (var placeholder in placeholders.Where(p => p.Kind == OutputNamePlaceholderKind.UpstreamFileName))
                {
                    var reference = placeholder.Reference!;
                    if (!nodeById.TryGetValue(reference.TaskId, out var upstream))
                        throw new WorkflowDefinitionException(
                            $"{where}: {placeholder.Text} refers to unknown task '{reference.TaskId}'.");

                    if (!upstream.OutputFileNames.ContainsKey(reference.OutputKey))
                        throw new WorkflowDefinitionException(
                            $"{where}: {placeholder.Text} refers to unknown output key '{reference.OutputKey}' on task '{reference.TaskId}'.");

                    if (!ancestors[node.Id].Contains(reference.TaskId))
                        throw new WorkflowDefinitionException(
                            $"{where}: {placeholder.Text} refers to task '{reference.TaskId}', which is not upstream of " +
                            $"'{node.Id}'. Only tasks whose outputs '{node.Id}' uses, directly or through other tasks, " +
                            "are sure to have run by then.");
                }
            }
        }
    }
}
