using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.RiskLevelQuestionValidationV01;

/// <summary>
/// Builds the RLQ_v01 <see cref="ValidationPipelineProfile{T}"/>. Mirrors
/// <c>ClqV02Profile.Build</c> with the RLQ differences:
///   - sections only (empty chapterRows) — section name + question text both read from
///     column D, so the layout's section-name and question-text columns are both
///     <c>config.TextColumn</c>;
///   - the RLQ path parses with <c>RlqV01QuestionParser</c> and runs
///     <see cref="ValidationPipeline.RunFromParsed{T}"/>, so <see cref="RecordFactory"/> is
///     never reached — it is a documenting throw rather than a real factory;
///   - one DV-role: the answer column (H), stamping the four answer-DV fields exactly as the
///     CLQ answer DV-role does;
///   - extensions (excerpt): RequiredInputCellAnyValue for column L
///     (material-change, role "material-change") and column H (answer, role "answer"),
///     both emitting input-cell.{role}.missing (Error) when blank; plus
///     WithinYearStructureCheck for the XrefId column (Q), emitting
///     structure.question-removed / structure.question-added (Error) — filter-free,
///     since the gate guarantees clean keys before any extension runs; and
///     QuestionTextAlteredCell for column D (question text), emitting
///     static-cell.reference-text-altered (Warning) when the response changed the text;
///   - the identity-integrity gate (opt-in): MalformedKeyCheck for column Q (XrefId),
///     emitting structure.xrefid-empty-or-duplicated (Fatal) for blank or duplicate keys,
///     carried in IdentityGateCheck with HaltOnMalformedKeys=true so any malformed key
///     halts the chain (emits ONLY the gate findings) before the input checks run.
/// </summary>
public static class RlqV01Profile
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
    public static ValidationPipelineProfile<RlqV01Question> Build(
        RlqV01Config config, string? previousXrefIdColumn = null, IReadOnlySet<string>? allowedEmptyAnswers = null,
        ConsistencyRuleList? consistencyRules = null)
    {
        // A question the allowed-empty list names (key = bare XrefId).
        bool Listed(RlqV01Question q) =>
            allowedEmptyAnswers?.Contains(AllowedEmptyAnswerList.AnswerKey(q.XrefId, null)) ?? false;

        // Identity-integrity gate check: surfaces blank/duplicate XrefId keys (column Q) as
        // structure.xrefid-empty-or-duplicated (Fatal). Lifted out of Extensions into the gate
        // slot so that any malformed key halts the chain before the input/structure checks run.
        var gateCheck = new MalformedKeyCheck<RlqV01Question>(
            config.XrefIdColumn, previousColumn: previousXrefIdColumn ?? config.XrefIdColumn);

        return new ValidationPipelineProfile<RlqV01Question>(
            SheetName: config.SheetName,
            Layout: LayoutParser.Parse(
                [],                  // RLQ has no chapters — sections only
                config.SectionRows,
                config.TextColumn,   // chapter-name column (unused — no chapters)
                config.TextColumn,   // section-name column = D
                config.TextColumn),  // question-text column = D
            RecordFactory: _ => throw new InvalidOperationException(
                "RLQ uses RlqV01QuestionParser; RecordFactory is not used"),
            DvRoles:
            [
                (Column: config.AnswerColumn,
                 ApplyDv: (RlqV01Question q, ExcelCellStructure cell) => q with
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
                 ApplyDv: (RlqV01Question q, ExcelCellStructure cell) => q with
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
                new RequiredInputCellAnyValue<RlqV01Question>(
                    valueSelector:      q => q.MaterialChange,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:               "material-change",
                    column:             config.MaterialChangeColumn,
                    missingMessage:     InputCellMessages.MaterialChangeMissing,
                    allowedBlank:       Listed),
                new RequiredInputCellAnyValue<RlqV01Question>(
                    valueSelector:      q => q.Answer,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:               "answer",
                    column:             config.AnswerColumn,
                    allowedBlank:       Listed),
                new WithinYearStructureCheck<RlqV01Question>(
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    column:             config.XrefIdColumn),
                // The response changed the question text (user decision 2026-12-21).
                new QuestionTextAlteredCell<RlqV01Question>(
                    textRowSelector:    q => q.RowNumber,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    column:             config.TextColumn,
                    auditorColumns:     AuditorColumn.All(config.QuestionNumberColumn, config.GuidanceColumn,
                                            config.RequestedTypeColumn, config.RequestedExplanationColumn),
                    auditorRowsSelector: q => q.ExplanationRows.Select((r, i) => new AuditorRowView(
                                            RowKey(i), AnswerKey: "", r.RowNumber, q.ProvidedBy, q.RequestedType,
                                            AuditorColumn.Texts(r.Auditor, r.Requested)))),
                new FrozenConstraintCell<RlqV01Question>(
                    dvTypeSelector:     q => q.AnswerDvType,
                    dvOperatorSelector: q => q.AnswerDvOperator,
                    dvFormulaSelector:  q => q.AnswerDvFormula,
                    dvFormula2Selector: q => q.AnswerDvFormula2,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:   "answer-dv",
                    column: config.AnswerColumn),
                new FrozenConstraintCell<RlqV01Question>(
                    dvTypeSelector:     q => q.MaterialChangeDvType,
                    dvOperatorSelector: q => q.MaterialChangeDvOperator,
                    dvFormulaSelector:  q => q.MaterialChangeDvFormula,
                    dvFormula2Selector: q => q.MaterialChangeDvFormula2,
                    providedBySelector: q => q.ProvidedBy,
                    requestedDataSelector: q => q.RequestedType,
                    role:   "material-change-dv",
                    column: config.MaterialChangeColumn),
                new DvConformanceCell<RlqV01Question>(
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
                new DvConformanceCell<RlqV01Question>(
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
                // Cross-year numeric deviation (finding 6a): a confidently-matched (Agree) answer
                // that moved from the previous year by >= DeviationThreshold, for WholeNumber/Decimal
                // answer DVs only. Reads the answer (H) value and its frozen DV type (template, current
                // fallback). Emits cross-year.answer-deviation (Information).
                new CrossYearDeviationCell<RlqV01Question>(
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
                // Per-row explanation completeness (finding 6b): for each explanation row where a
                // request (I) is present but the current explanation (K) is blank, emit one finding
                // at K{row}. Input-only (current workbook); one finding per offending row.
                // A listed question whose answer (H) is blank needs no explanation; once filled, it does.
                new ExplanationCompletenessCell<RlqV01Question>(
                    q => AllowedEmptyAnswerList.IsAllowedBlank(allowedEmptyAnswers, q.XrefId, null, q.Answer)
                        ? []
                        : q.ExplanationRows.Select((r, i) => new ExplanationRowView(
                            r.Requested, r.Current, r.RowNumber, q.ProvidedBy, RequestedType: q.RequestedType, Key: RowKey(i))),
                    config.CurrentExplanationColumn,
                    // The template decides what is requested (user decision 2026-12-28).
                    templateRequestsSelector: q => q.ExplanationRows.Select((r, i) => ((string?)RowKey(i), r.Requested))),
                // The configured rules between numeric answers (only with a consistency-rules file).
                .. ConsistencyRuleCheck.For<RlqV01Question>(consistencyRules, q =>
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
