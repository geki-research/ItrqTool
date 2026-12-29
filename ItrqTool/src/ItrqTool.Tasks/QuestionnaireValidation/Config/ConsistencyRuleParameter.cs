using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.WorksheetStructure;

using ItrqTool.Domain;

namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

/// <summary>
/// The optional <c>consistencyRulesFullFilename</c> node parameter of the GD and RLQ validation tasks: a
/// <see cref="ConsistencyRuleList"/> file, absolute or relative to the application directory. Shared by the
/// tasks so the parameter, the file error and the template check read the same everywhere.
/// </summary>
public static class ConsistencyRuleParameter
{
    public const string Key = "consistencyRulesFullFilename";

    /// <summary>The resolved path, or null when the parameter is absent or empty (no rules).</summary>
    public static string? ReadPath(IReadOnlyDictionary<string, string> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return parameters.TryGetValue(Key, out var raw) && !string.IsNullOrEmpty(raw)
            ? ConfigPathResolver.Resolve(raw)
            : null;
    }

    /// <summary>Loads the file; <paramref name="path"/> null gives no rules. A problem is returned as the message.</summary>
    public static async Task<(ConsistencyRuleList? Rules, string? Error)> LoadAsync(
        string? path, WorksheetSchemaRef structure, CancellationToken ct)
    {
        if (path is null)
            return (null, null);
        try
        {
            return (ConsistencyRuleList.Load(await JsonTextFile.ReadAsync(path, ct), structure), null);
        }
        catch (ConfigException ex)
        {
            return (null, FileError(path, ex.Message));
        }
    }

    /// <summary>
    /// The error message when a rule uses an id that is not a numeric answer of the empty template; null when
    /// all are fine or there are no rules.
    /// </summary>
    public static string? TemplateError(
        ConsistencyRuleList? rules, string? path, IEnumerable<(string Key, string? DvType)> templateAnswers)
    {
        var problems = rules?.TemplateProblems(templateAnswers) ?? [];
        return problems.Count == 0 ? null : FileError(path, string.Join("; ", problems) + ".");
    }

    private static string FileError(string? path, string problem) => $"Consistency rules file error ({path}): {problem}";
}
