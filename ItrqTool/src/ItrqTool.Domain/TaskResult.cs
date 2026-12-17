namespace ItrqTool.Domain;

public record TaskResult(
    bool Succeeded,
    IReadOnlyList<TaskMessage> Messages,
    TimeSpan Duration
)
{
    /// <summary>
    /// Paths actually written, by output key, for a task that chose an output's file name at run time
    /// (e.g. keeping a selected source file's name). Each path must lie directly in the working directory
    /// and each key must be a declared output key. Null, or a declared key not listed here: the declared
    /// path from <see cref="TaskExecutionContext.OutputPaths"/> stands.
    /// </summary>
    public IReadOnlyDictionary<string, string>? ProducedOutputPaths { get; init; }
}
