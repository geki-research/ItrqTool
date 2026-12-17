using System.Globalization;
using ItrqTool.Domain.Validation;

namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

/// <summary>
/// The task settings of a validation node configured by structure files (GD, RLQ), read from the
/// workflow node's <c>parameters</c> (structure lives in the structure file, settings live here):
/// <list type="bullet">
/// <item><c>deviationThreshold</c> — required; relative cross-year threshold as a fraction
///   (<c>"0.25"</c> = 25 %), invariant culture, finite, ≥ 0.</item>
/// <item><c>materialChangeExplanationTriggers</c> — GD v02 and RLQ v02 only, required there; the L values that make
///   M required, semicolon-separated (<c>"Yes"</c>, <c>"Yes;Partly"</c>).</item>
/// <item><c>severityOverrides</c> — optional; <c>id=Severity</c> pairs, semicolon-separated
///   (<c>"cross-year.answer-deviation=Information"</c>). Severity is a <see cref="FindingEvaluation"/>
///   name. Ids are checked against the finding catalogue later, by the pipeline.</item>
/// </list>
/// The optional <c>requestedDataNotApplicable</c> parameter is read separately by every validation task
/// (<see cref="RequestedDataParameter"/>).
/// </summary>
public sealed record ValidationTaskSettings(
    double DeviationThreshold,
    IReadOnlyList<string> MaterialChangeExplanationTriggers,
    IReadOnlyDictionary<string, FindingEvaluation> SeverityOverrides)
{
    public const string DeviationThresholdKey = "deviationThreshold";
    public const string TriggersKey           = "materialChangeExplanationTriggers";
    public const string SeverityOverridesKey  = SeverityOverridesParameter.Key;

    /// <summary>
    /// Reads the settings from <paramref name="parameters"/>. <paramref name="withTriggers"/> is true for
    /// a v02 task (triggers required) and false for a v01 task (the parameter must be absent). Returns every
    /// problem found; <paramref name="result"/> is non-null only when there are none.
    /// </summary>
    public static IReadOnlyList<string> TryParse(
        IReadOnlyDictionary<string, string> parameters,
        bool withTriggers,
        out ValidationTaskSettings? result)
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

        // severityOverrides (shared with the other structure-file validators)
        parameters.TryGetValue(SeverityOverridesKey, out var rawOverrides);
        var overrides = SeverityOverridesParameter.Parse(rawOverrides, errors);

        result = errors.Count == 0 ? new ValidationTaskSettings(threshold, triggers, overrides) : null;
        return errors;
    }
}
