using Microsoft.Extensions.Logging;

namespace ItrqTool.Domain;

public record TaskExecutionContext(
    string TaskId,
    IReadOnlyDictionary<string, string> InputPaths,
    IReadOnlyDictionary<string, string> OutputPaths,
    ILogger Logger,
    string WorkingDirectory
)
{
    public IReadOnlyDictionary<string, string> Parameters { get; init; }
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The files the earlier tasks of this run produced: full path → id of the task. The session checks the declared
    /// output names against it; a task that picks an output's name itself must check that name before it writes.
    /// </summary>
    public IReadOnlyDictionary<string, string> TakenOutputPaths { get; init; }
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
