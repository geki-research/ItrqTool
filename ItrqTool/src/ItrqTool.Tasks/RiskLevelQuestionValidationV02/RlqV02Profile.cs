using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.RiskLevelQuestionValidationV02;

/// <summary>
/// Builds the RLQ_v02 <see cref="ValidationPipelineProfile{T}"/>. Mirrors
/// <c>RlqV01Profile.Build</c> with the v02 additions:
///   - M (HowExplanation) is conditionally required when L (MaterialChange) holds a
///     value from the configured trigger set (<see cref="ConditionalRequirement{T}"/>);
///   - the configured trigger values must appear in L's template DV vocabulary
///     (<see cref="ConfiguredTriggerInDvList{T}"/>);
///   - provided-by maps to P (was O in v01); xref-id maps to R (was Q in v01).
/// M has NO data-validation — no DV-role is added for M. The DvRangeRefResolver
/// post-patch pass for H and L is preserved in the task's ReadParsePatch.
/// </summary>
public static class RlqV02Profile
{
    /// <param name="config">The runtime config of the current response and the empty template.</param>
    /// <param name="previousXrefIdColumn">
    /// XrefId column of the previous response when it is read with its own structure file; a malformed
    /// previous key is reported there. Null = <c>config.XrefIdColumn</c> (inject and single-file callers).
    /// </param>
    /// <param name="allowedEmptyAnswers">
    /// Keys of the questions the current response may leave empty (<see cref="AllowedEmptyAnswerList.Keys"/>:
    /// the bare XrefId, as RLQ has one answer per question); null = none (the shipped behaviour). A listed
    /// question's blank H and L are not reported, and while H is blank its requested explanations (K) are
    /// not required either.
    /// </param>
    /// <param name="consistencyRules">Rules between numeric answers; null = none (the shipped behaviour).</param>
    public static ValidationPipelineProfile<RlqV02Question> Build(
        RlqV02Config config, string? previousXrefIdColumn = null, IReadOnlySet<string>? allowedEmptyAnswers = null,
        ConsistencyRuleList? consistencyRules = null)
    {
        // A question the allowed-empty list names (key = bare XrefId).
        bool Listed(RlqV02Question q) =>
            allowedEmptyAnswers?.Contains(AllowedEmptyAnswerList.AnswerKey(q.XrefId, null)) ?? false;

        var gateCheck = new MalformedKeyCheck<RlqV02Question>(
            config.XrefIdColumn, previousColumn: previousXrefIdColumn ?? config.XrefIdColumn);

        return new ValidationPipelineProfile<RlqV02Question>(
            SheetName: config.SheetName,
            Layout: LayoutParser.Parse(
                [],                  // RLQ has no chapters — sections only
                config.SectionRows,
                config.TextColumn,   // chapter-name column (unused — no chapters)
                config.TextColumn,   // section-name column = D
                config.TextColumn),  // question-text column = D
            RecordFactory: _ => throw new InvalidOperationException(
                "RLQ uses RlqV02QuestionParser; RecordFactory is not used"),
            DvRoles:
            [
                (Column: config.AnswerColumn,
                 ApplyDv: (RlqV02Question q, ExcelCellStructure cell) => q with
                 {
                     AnswerDvType     = cell.DataValidationType,
                     AnswerDvFormula  = cell.DataValidationFormula,
                     AnswerDvOperator = cell.DataValidationOperator,
                     AnswerDvFormula2 = cell.DataValidationFormula2,
                     // Locale-safe native for DV-conformance (read from the SAME cell as the text
                     // value; never a re-stringify of it). The patcher runs per workbook, so this
                     // lands the native on the CURRENT record — which is what DvConformanceCell's
                     // value-from-cur / DV-from-tmpl split requires.
                     AnswerNativeValue = cell.NativeValue,
                     AnswerDvListValues =
                         string.Equals(cell.DataValidationType, "List", StringComparison.OrdinalIgnoreCase)
                         && DvListParser.ClassifySource(cell.DataValidationFormula ?? "") == DvListSourceKind.Inline
                             ? DvListParser.ParseInline(cell.DataValidationFormula ?? "")
                             : null,
                 }),
                (Column: config.MaterialChangeColumn,
                 ApplyDv: (RlqV02Question q, ExcelCellStructure cell) => q with
                 {
                     MaterialChangeDvType     = cell.DataValidationType,
                     MaterialChangeDvFormula  = cell.DataValidationFormula,
                     MaterialChangeDvOperator = cell.DataValidationOperator,
                     MaterialChangeDvFormula2 = cell.DataValidationFormula2,
                     MaterialChangeDvListValues =
                         string.Equals(cell.DataValidationType, "List", StringComparison.OrdinalIgnoreCase)
                         && DvListParser.ClassifySource(cell.DataValidationFormula ?? "") == DvListSourceKind.Inline
                             ? DvListParser.ParseInline(cell.DataValidationFormula ?? "")
                             : null,
                 }),
            ],
            // The section-header stop runs in the task; its descriptor is registered so severityOverrides accepts it.
            BaselineDescriptors: [SectionHeaderGate.Descriptor],
            RunBaseline: (alignment, emitter) => [],
            Extensions:
            [
                new RequiredInputCellAnyValue<RlqV02Question>(
                    valueSelector:      q => q.MaterialChange,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:               "material-change",
                    column:             config.MaterialChangeColumn,
                    missingMessage:     InputCellMessages.MaterialChangeMissing,
                    allowedBlank:       Listed),
                new RequiredInputCellAnyValue<RlqV02Question>(
                    valueSelector:      q => q.Answer,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:               "answer",
                    column:             config.AnswerColumn,
                    allowedBlank:       Listed),
                new WithinYearStructureCheck<RlqV02Question>(
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    column:             config.XrefIdColumn),
                // The response changed the question text (user decision 2026-12-21).
                new QuestionTextAlteredCell<RlqV02Question>(
                    textRowSelector:    q => q.RowNumber,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    column:             config.TextColumn,
                    auditorColumns:     AuditorColumn.All(config.QuestionNumberColumn, config.GuidanceColumn,
                                            config.RequestedTypeColumn, config.RequestedExplanationColumn),
                    auditorRowsSelector: q => q.ExplanationRows.Select((r, i) => new AuditorRowView(
                                            RowKey(i), AnswerKey: "", r.RowNumber, q.ProvidedBy, q.RequestedType,
                                            AuditorColumn.Texts(r.Auditor, r.Requested)))),
                new FrozenConstraintCell<RlqV02Question>(
                    dvTypeSelector:     q => q.AnswerDvType,
                    dvOperatorSelector: q => q.AnswerDvOperator,
                    dvFormulaSelector:  q => q.AnswerDvFormula,
                    dvFormula2Selector: q => q.AnswerDvFormula2,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:   "answer-dv",
                    column: config.AnswerColumn),
                new FrozenConstraintCell<RlqV02Question>(
                    dvTypeSelector:     q => q.MaterialChangeDvType,
                    dvOperatorSelector: q => q.MaterialChangeDvOperator,
                    dvFormulaSelector:  q => q.MaterialChangeDvFormula,
                    dvFormula2Selector: q => q.MaterialChangeDvFormula2,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:   "material-change-dv",
                    column: config.MaterialChangeColumn),
                new DvConformanceCell<RlqV02Question>(
                    valueSelector:      q => q.Answer,
                    dvTypeSelector:     q => q.AnswerDvType,
                    dvOperatorSelector: q => q.AnswerDvOperator,
                    dvFormulaSelector:  q => q.AnswerDvFormula,
                    dvFormula2Selector: q => q.AnswerDvFormula2,
                    listValuesSelector: q => q.AnswerDvListValues,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:   "answer",
                    column: config.AnswerColumn,
                    nativeSelector: q => q.AnswerNativeValue),
                // No nativeSelector here — L is a List DV, and the evaluator's native compare only
                // fires for WholeNumber/Decimal. The asymmetry with the answer site is intentional.
                new DvConformanceCell<RlqV02Question>(
                    valueSelector:      q => q.MaterialChange,
                    dvTypeSelector:     q => q.MaterialChangeDvType,
                    dvOperatorSelector: q => q.MaterialChangeDvOperator,
                    dvFormulaSelector:  q => q.MaterialChangeDvFormula,
                    dvFormula2Selector: q => q.MaterialChangeDvFormula2,
                    listValuesSelector: q => q.MaterialChangeDvListValues,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:   "material-change",
                    column: config.MaterialChangeColumn),
                new CrossYearDeviationCell<RlqV02Question>(
                    answerSelector:         q => q.Answer,
                    templateDvTypeSelector: q => q.AnswerDvType,
                    currentDvTypeSelector:  q => q.AnswerDvType,
                    providedBySelector:     q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:      "answer",
                    column:    config.AnswerColumn,
                    threshold: config.DeviationThreshold,
                    // One selector, both sides: the patcher stamps the native per workbook, so the
                    // previous record carries its own. Keeps a comma-decimal answer from being
                    // silently read as a thousands-grouped integer on either side of the compare.
                    nativeSelector: q => q.AnswerNativeValue,
                    // Quoted in the message (the question 'material change of definition').
                    materialChangeSelector: q => q.MaterialChange,
                    // Skip small numbers: max(|cur|, |prev|) below deviationMinimumValue is not checked.
                    minimumValue: config.DeviationMinimumValue),
                // A listed question whose answer (H) is blank needs no explanation; once filled, it does.
                new ExplanationCompletenessCell<RlqV02Question>(
                    q => AllowedEmptyAnswerList.IsAllowedBlank(allowedEmptyAnswers, q.XrefId, null, q.Answer)
                        ? []
                        : q.ExplanationRows.Select((r, i) => new ExplanationRowView(
                            r.Requested, r.Current, r.RowNumber, q.ProvidedBy, RequestedType: q.RequestedType, Key: RowKey(i))),
                    config.CurrentExplanationColumn,
                    // The template decides what is requested (user decision 2026-12-28).
                    templateRequestsSelector: q => q.ExplanationRows.Select((r, i) => ((string?)RowKey(i), r.Requested))),
                // Rule 1 — M is conditionally required when L is in the configured trigger set.
                new ConditionalRequirement<RlqV02Question>(
                    targetValueSelector:  q => q.HowExplanation,
                    triggerValueSelector: q => q.MaterialChange,
                    providedBySelector:   q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:          "material-change-explanation",
                    targetColumn:  config.HowExplanationColumn,
                    triggerColumn: config.MaterialChangeColumn,
                    triggerValues: config.MaterialChangeExplanationTriggers),
                // Rule 2 — the configured trigger(s) must be in L's template DV vocabulary.
                new ConfiguredTriggerInDvList<RlqV02Question>(
                    triggerDvListValuesSelector: q => q.MaterialChangeDvListValues,
                    role:                    "material-change-explanation",
                    triggerColumn:           config.MaterialChangeColumn,
                    configuredTriggerValues: config.MaterialChangeExplanationTriggers),
                // The configured rules between numeric answers (only with a consistency-rules file).
                .. ConsistencyRuleCheck.For<RlqV02Question>(consistencyRules, q =>
                [
                    new ConsistencyAnswerView(
                        AllowedEmptyAnswerList.AnswerKey(q.XrefId, null), $"{config.AnswerColumn}{q.RowNumber}",
                        q.Answer, q.AnswerNativeValue, q.QuestionNumber, q.ProvidedBy),
                ]),
            ],
            HaltOnMalformedKeys: true,
            IdentityGateCheck: gateCheck,
            // The years are matched by XrefId only, whatever the wording (PO decision 2026-12-21).
            CrossYearByXrefIdOnly: true);
    }

    // The rows of an RLQ question carry one XrefId, so a row is identified by its position in the question.
    private static string RowKey(int index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
