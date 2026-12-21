using ItrqTool.Domain.Validation;

namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

/// <summary>
/// The <c>severityOverrides</c> node parameter of validation tasks configured by structure file + node
/// parameters (GD, RLE): optional <c>id=Severity</c> pairs, semicolon-separated
/// (<c>"cross-year.answer-deviation=Warning"</c>). Severity is a <see cref="FindingEvaluation"/>
/// name (case-insensitive; numbers are rejected). Ids are checked against the task's finding catalogue
/// separately.
/// </summary>
public static class SeverityOverridesParameter
{
    public const string Key = "severityOverrides";

    /// <summary>
    /// Parses <paramref name="raw"/> (absent or blank → no overrides). Every problem is appended to
    /// <paramref name="errors"/>; the returned map holds the well-formed entries.
    /// </summary>
    public static IReadOnlyDictionary<string, FindingEvaluation> Parse(string? raw, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var overrides = new Dictionary<string, FindingEvaluation>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(raw))
            return overrides;

        foreach (var pair in raw.Split(';'))
        {
            var trimmed = pair.Trim();
            if (trimmed.Length == 0)
            {
                errors.Add($"{Key} contains an empty entry.");
                continue;
            }
            var eq = trimmed.IndexOf('=');
            var id = eq < 0 ? "" : trimmed[..eq].Trim();
            var severity = eq < 0 ? "" : trimmed[(eq + 1)..].Trim();
            if (id.Length == 0 || severity.Length == 0 || severity.Contains('='))
            {
                errors.Add($"{Key} entry '{trimmed}' is not of the form id=Severity.");
                continue;
            }
            if (!TryParseSeverity(severity, out var evaluation))
            {
                errors.Add($"{Key} entry '{trimmed}': '{severity}' is not a severity " +
                           $"({string.Join(", ", Enum.GetNames<FindingEvaluation>())}).");
                continue;
            }
            if (!overrides.TryAdd(id, evaluation))
                errors.Add($"{Key} names '{id}' more than once.");
        }
        return overrides;
    }

    // Names only (case-insensitive) — a number would parse as an enum value but is not a severity name.
    internal static bool TryParseSeverity(string text, out FindingEvaluation evaluation)
    {
        evaluation = default;
        return text.Length > 0 && char.IsLetter(text[0])
               && Enum.TryParse(text, ignoreCase: true, out evaluation)
               && Enum.IsDefined(evaluation);
    }
}
