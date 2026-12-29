using System.Globalization;
using ItrqTool.Domain.Validation;

namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

/// <summary>
/// The task settings of the CLQ validation nodes (<c>ControlLevelQuestionValidation_v01</c> / <c>_v02</c> /
/// <c>_v02_prev_v01</c> / <c>_v01_prev_v02</c>), read
/// from the workflow node's <c>parameters</c> (structure lives in the CLQ structure file, settings live here):
/// <list type="bullet">
/// <item><c>allowedAnswers</c> — required; the answers H may hold, semicolon-separated, in the order the
///   <c>answer-not-in-allowed-set</c> message lists them (<c>"1;2;3;4"</c>).</item>
/// <item><c>allowedStabilityAnswers</c> — current version v02 only, required there; the answers K may hold (<c>"Yes;No"</c>).</item>
/// <item><c>deviationThreshold</c> — required; the ABSOLUTE cross-year threshold, a whole number &gt; 0
///   (<c>"2"</c>: 1 → 3 is flagged, 1 → 2 is not). Unlike the relative fraction of GD/RLQ
///   (<see cref="ValidationTaskSettings"/>).</item>
/// <item><c>checkLastYearsAnswerColumn</c> — required (user decision 2026-12-22); <c>true</c> or <c>false</c>, any letter
///   case: whether "Last Year's Answer" in the current workbook (F) is compared with the answer in the previous
///   workbook (H), finding <c>static-cell.previous-answer-altered</c>. The answer deviation check is separate.</item>
/// <item><c>severityOverrides</c> — optional; <c>id=Severity</c> pairs (<see cref="SeverityOverridesParameter"/>).
///   Ids are checked against the finding catalogue later, by the pipeline.</item>
/// </list>
/// <c>materialChangeExplanationTriggers</c> and <c>deviationMinimumValue</c> belong to GD/RLQ and are rejected,
/// and so is every name the task does not know (<see cref="KnownParameters"/>).
/// The optional <c>requestedDataNotApplicable</c> parameter is read separately (<see cref="RequestedDataParameter"/>).
/// </summary>
public sealed record ClqValidationTaskSettings(
    IReadOnlyList<string> AllowedAnswers,
    IReadOnlyList<string> AllowedStabilityAnswers,
    int DeviationThreshold,
    bool CheckLastYearsAnswerColumn,
    IReadOnlyDictionary<string, FindingEvaluation> SeverityOverrides)
{
    public const string AllowedAnswersKey          = "allowedAnswers";
    public const string AllowedStabilityAnswersKey = "allowedStabilityAnswers";
    public const string DeviationThresholdKey      = ValidationTaskSettings.DeviationThresholdKey;
    public const string CheckLastYearsAnswerColumnKey = "checkLastYearsAnswerColumn";
    public const string SeverityOverridesKey       = SeverityOverridesParameter.Key;

    /// <summary>
    /// Reads the settings from <paramref name="parameters"/>. <paramref name="withStability"/> is true when the
    /// current response is v02 (<c>allowedStabilityAnswers</c> required) and false when it is v01 (the parameter must be absent).
    /// Returns every problem found; <paramref name="result"/> is non-null only when there are none.
    /// </summary>
    public static IReadOnlyList<string> TryParse(
        IReadOnlyDictionary<string, string> parameters,
        bool withStability,
        out ClqValidationTaskSettings? result)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var errors = new List<string>();

        var allowedAnswers = ReadList(parameters, AllowedAnswersKey, errors);

        IReadOnlyList<string> allowedStability = [];
        if (withStability)
            allowedStability = ReadList(parameters, AllowedStabilityAnswersKey, errors);
        else if (parameters.ContainsKey(AllowedStabilityAnswersKey))
            errors.Add(NotUsed(AllowedStabilityAnswersKey));

        // deviationThreshold: absolute, whole number > 0
        int threshold = 0;
        if (!parameters.TryGetValue(DeviationThresholdKey, out var rawThreshold) || string.IsNullOrWhiteSpace(rawThreshold))
            errors.Add($"{DeviationThresholdKey} is required.");
        else if (!int.TryParse(rawThreshold.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out threshold))
            errors.Add($"{DeviationThresholdKey} '{rawThreshold}' is not a whole number (e.g. 2).");
        else if (threshold <= 0)
            errors.Add($"{DeviationThresholdKey} must be greater than 0 (found {rawThreshold.Trim()}).");

        bool checkLastYearsAnswer = false;
        if (!parameters.TryGetValue(CheckLastYearsAnswerColumnKey, out var rawCheck) || string.IsNullOrWhiteSpace(rawCheck))
            errors.Add($"{CheckLastYearsAnswerColumnKey} is required (true or false).");
        else if (!bool.TryParse(rawCheck, out checkLastYearsAnswer))
            errors.Add($"{CheckLastYearsAnswerColumnKey} '{rawCheck}' is not true or false.");

        // GD/RLQ settings have no meaning here.
        if (parameters.ContainsKey(ValidationTaskSettings.TriggersKey))
            errors.Add(NotUsed(ValidationTaskSettings.TriggersKey));
        if (parameters.ContainsKey(ValidationTaskSettings.DeviationMinimumValueKey))
            errors.Add(NotUsed(ValidationTaskSettings.DeviationMinimumValueKey));

        KnownParameters.AddUnknown(parameters, KnownParameters.Clq(withStability), errors,
            AllowedStabilityAnswersKey, ValidationTaskSettings.TriggersKey, ValidationTaskSettings.DeviationMinimumValueKey);

        parameters.TryGetValue(SeverityOverridesKey, out var rawOverrides);
        var overrides = SeverityOverridesParameter.Parse(rawOverrides, errors);

        result = errors.Count == 0
            ? new ClqValidationTaskSettings(allowedAnswers, allowedStability, threshold, checkLastYearsAnswer, overrides)
            : null;
        return errors;
    }

    // A required ';'-separated list: trimmed entries, none empty, order kept.
    private static IReadOnlyList<string> ReadList(
        IReadOnlyDictionary<string, string> parameters, string key, List<string> errors)
    {
        if (!parameters.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            errors.Add($"{key} is required.");
            return [];
        }
        var parts = raw.Split(';').Select(p => p.Trim()).ToList();
        if (parts.Any(p => p.Length == 0))
        {
            errors.Add($"{key} '{raw}' contains an empty entry.");
            return [];
        }
        return parts;
    }

    private static string NotUsed(string key) => $"{key} is not used by this task; remove it.";
}
