namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

/// <summary>
/// The parameter names a validation or identity-check node may carry. A name the task does not know stops the
/// task (user decision 2026-12-28): ignoring it would switch an optional check off without a word, e.g. a
/// misspelt <c>consistencyRulesFullFilename</c>. Letter case doesn't matter, as in the workflow
/// loader, which keys the parameters case-insensitively.
/// </summary>
public static class KnownParameters
{
    public const string Structure          = "structureFullFilename";
    public const string CurrentStructure   = "currentStructureFullFilename";
    public const string PreviousStructure  = "previousStructureFullFilename";
    public const string AllowedEmptyAnswers = "allowedEmptyAnswersFullFilename";

    /// <summary>GCL: one structure file, no previous response.</summary>
    public static IReadOnlyList<string> SingleStructure { get; } =
        [Structure, SeverityOverridesParameter.Key, RequestedDataParameter.Key];

    /// <summary>RLE, ISA: a structure file per reference year.</summary>
    public static IReadOnlyList<string> TwoStructures { get; } =
        [CurrentStructure, PreviousStructure, SeverityOverridesParameter.Key, RequestedDataParameter.Key];

    /// <summary>GD, RLQ; <paramref name="withTriggers"/> for a v02 current response.</summary>
    public static IReadOnlyList<string> GdRlq(bool withTriggers) =>
    [
        CurrentStructure, PreviousStructure,
        ValidationTaskSettings.DeviationThresholdKey, ValidationTaskSettings.DeviationMinimumValueKey,
        .. withTriggers ? [ValidationTaskSettings.TriggersKey] : Array.Empty<string>(),
        AllowedEmptyAnswers, ConsistencyRuleParameter.Key, SeverityOverridesParameter.Key, RequestedDataParameter.Key,
    ];

    /// <summary>CLQ; <paramref name="withStability"/> for a v02 current response.</summary>
    public static IReadOnlyList<string> Clq(bool withStability) =>
    [
        CurrentStructure, PreviousStructure,
        ClqValidationTaskSettings.AllowedAnswersKey,
        .. withStability ? [ClqValidationTaskSettings.AllowedStabilityAnswersKey] : Array.Empty<string>(),
        ClqValidationTaskSettings.DeviationThresholdKey, ClqValidationTaskSettings.CheckLastYearsAnswerColumnKey,
        AllowedEmptyAnswers, SeverityOverridesParameter.Key, RequestedDataParameter.Key,
    ];

    /// <summary>
    /// Adds one error per name in <paramref name="parameters"/> that is not in <paramref name="known"/>.
    /// Names in <paramref name="reportedElsewhere"/> are skipped: the caller rejects them with its own message.
    /// </summary>
    public static void AddUnknown(
        IReadOnlyDictionary<string, string> parameters, IReadOnlyList<string> known, ICollection<string> errors,
        params string[] reportedElsewhere)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(errors);
        foreach (var name in parameters.Keys
                     .Where(k => !known.Contains(k, StringComparer.OrdinalIgnoreCase)
                                 && !reportedElsewhere.Contains(k, StringComparer.OrdinalIgnoreCase))
                     .Order(StringComparer.Ordinal))
            errors.Add($"'{name}' is not a parameter of this task (known: {string.Join(", ", known)}).");
    }
}
