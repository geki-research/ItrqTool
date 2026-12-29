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
/// <item><c>deviationMinimumValue</c> — optional, default 0; the cross-year deviation is checked only when the
///   larger of |current| and |previous| is at least this value (<c>"10"</c>: 2 → 4 is not checked, 5 → 500 is).
///   Invariant culture, finite, ≥ 0.</item>
/// <item><c>severityOverrides</c> — optional; <c>id=Severity</c> pairs, semicolon-separated
///   (<c>"cross-year.answer-deviation=Warning"</c>). Severity is a <see cref="FindingEvaluation"/>
///   name. Ids are checked against the finding catalogue later, by the pipeline.</item>
/// </list>
/// A name the task does not know is rejected (<see cref="KnownParameters"/>).
/// The optional <c>requestedDataNotApplicable</c> parameter is read separately by every validation task
/// (<see cref="RequestedDataParameter"/>).
/// </summary>
public sealed record ValidationTaskSettings(
    double DeviationThreshold,
    IReadOnlyList<string> MaterialChangeExplanationTriggers,
    IReadOnlyDictionary<string, FindingEvaluation> SeverityOverrides,
    double DeviationMinimumValue = 0)
{
    public const string DeviationThresholdKey = "deviationThreshold";
    public const string TriggersKey           = "materialChangeExplanationTriggers";
    public const string DeviationMinimumValueKey = "deviationMinimumValue";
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

        // deviationMinimumValue (optional; absent or blank = 0 = no minimum)
        double minimumValue = 0;
        if (parameters.TryGetValue(DeviationMinimumValueKey, out var rawMinimum) && !string.IsNullOrWhiteSpace(rawMinimum))
        {
            if (!double.TryParse(rawMinimum.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out minimumValue)
                || !double.IsFinite(minimumValue))
                errors.Add($"{DeviationMinimumValueKey} '{rawMinimum}' is not a number (use a decimal point, e.g. 10 or 0.5).");
            else if (minimumValue < 0)
                errors.Add($"{DeviationMinimumValueKey} must be >= 0 (found {rawMinimum.Trim()}).");
        }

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

        KnownParameters.AddUnknown(parameters, KnownParameters.GdRlq(withTriggers), errors, TriggersKey);

        // severityOverrides (shared with the other structure-file validators)
        parameters.TryGetValue(SeverityOverridesKey, out var rawOverrides);
        var overrides = SeverityOverridesParameter.Parse(rawOverrides, errors);

        result = errors.Count == 0 ? new ValidationTaskSettings(threshold, triggers, overrides, minimumValue) : null;
        return errors;
    }
}
