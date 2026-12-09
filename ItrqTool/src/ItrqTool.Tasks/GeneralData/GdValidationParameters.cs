using System.Globalization;
using ItrqTool.Domain.Validation;

namespace ItrqTool.Tasks.GeneralData;

/// <summary>
/// The task settings of a GD validation node, read from the workflow node's <c>parameters</c>
/// (structure lives in the GD structure file, settings live here):
/// <list type="bullet">
/// <item><c>deviationThreshold</c> — required; relative cross-year threshold as a fraction
///   (<c>"0.25"</c> = 25 %), invariant culture, finite, ≥ 0.</item>
/// <item><c>materialChangeExplanationTriggers</c> — GD v02 only, required there; the L values that make
///   M required, semicolon-separated (<c>"Yes"</c>, <c>"Yes;Partly"</c>).</item>
/// <item><c>severityOverrides</c> — optional; <c>id=Severity</c> pairs, semicolon-separated
///   (<c>"cross-year.answer-deviation=Information"</c>). Severity is a <see cref="FindingEvaluation"/>
///   name. Ids are checked against the finding catalogue later, by the pipeline.</item>
/// </list>
/// </summary>
public sealed record GdValidationParameters(
    double DeviationThreshold,
    IReadOnlyList<string> MaterialChangeExplanationTriggers,
    IReadOnlyDictionary<string, FindingEvaluation> SeverityOverrides)
{
    public const string DeviationThresholdKey = "deviationThreshold";
    public const string TriggersKey           = "materialChangeExplanationTriggers";
    public const string SeverityOverridesKey  = "severityOverrides";

    /// <summary>
    /// Reads the settings from <paramref name="parameters"/>. <paramref name="withTriggers"/> is true for
    /// GD v02 (triggers required) and false for GD v01 (the parameter must be absent). Returns every
    /// problem found; <paramref name="result"/> is non-null only when there are none.
    /// </summary>
    public static IReadOnlyList<string> TryParse(
        IReadOnlyDictionary<string, string> parameters,
        bool withTriggers,
        out GdValidationParameters? result)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var errors = new List<string>();

        // deviationThreshold
        double threshold = 0;
        if (!parameters.TryGetValue(DeviationThresholdKey, out var rawThreshold) || string.IsNullOrWhiteSpace(rawThreshold))
            errors.Add($"{DeviationThresholdKey} is required.");
        else if (!double.TryParse(rawThreshold.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out threshold)
                 || !double.IsFinite(threshold))
            errors.Add($"{DeviationThresholdKey} '{rawThreshold}' is not a number (use a decimal point, e.g. 0.25).");
        else if (threshold < 0)
            errors.Add($"{DeviationThresholdKey} must be >= 0 (found {rawThreshold.Trim()}).");

        // materialChangeExplanationTriggers
        IReadOnlyList<string> triggers = [];
        var hasTriggers = parameters.TryGetValue(TriggersKey, out var rawTriggers);
        if (withTriggers)
        {
            if (!hasTriggers || string.IsNullOrWhiteSpace(rawTriggers))
                errors.Add($"{TriggersKey} is required.");
            else
            {
                var parts = rawTriggers!.Split(';').Select(p => p.Trim()).ToList();
                if (parts.Any(p => p.Length == 0))
                    errors.Add($"{TriggersKey} '{rawTriggers}' contains an empty entry.");
                else
                    triggers = parts;
            }
        }
        else if (hasTriggers)
        {
            errors.Add($"{TriggersKey} is not used by this task; remove it.");
        }

        // severityOverrides
        var overrides = new Dictionary<string, FindingEvaluation>(StringComparer.Ordinal);
        if (parameters.TryGetValue(SeverityOverridesKey, out var rawOverrides) && !string.IsNullOrWhiteSpace(rawOverrides))
        {
            foreach (var pair in rawOverrides.Split(';'))
            {
                var trimmed = pair.Trim();
                if (trimmed.Length == 0)
                {
                    errors.Add($"{SeverityOverridesKey} contains an empty entry.");
                    continue;
                }
                var eq = trimmed.IndexOf('=');
                var id = eq < 0 ? "" : trimmed[..eq].Trim();
                var severity = eq < 0 ? "" : trimmed[(eq + 1)..].Trim();
                if (id.Length == 0 || severity.Length == 0 || severity.Contains('='))
                {
                    errors.Add($"{SeverityOverridesKey} entry '{trimmed}' is not of the form id=Severity.");
                    continue;
                }
                if (!TryParseSeverity(severity, out var evaluation))
                {
                    errors.Add($"{SeverityOverridesKey} entry '{trimmed}': '{severity}' is not a severity " +
                               $"({string.Join(", ", Enum.GetNames<FindingEvaluation>())}).");
                    continue;
                }
                if (!overrides.TryAdd(id, evaluation))
                    errors.Add($"{SeverityOverridesKey} names '{id}' more than once.");
            }
        }

        result = errors.Count == 0 ? new GdValidationParameters(threshold, triggers, overrides) : null;
        return errors;
    }

    // Names only (case-insensitive) — a number would parse as an enum value but is not a severity name.
    private static bool TryParseSeverity(string text, out FindingEvaluation evaluation)
    {
        evaluation = default;
        return char.IsLetter(text[0])
               && Enum.TryParse(text, ignoreCase: true, out evaluation)
               && Enum.IsDefined(evaluation);
    }
}
