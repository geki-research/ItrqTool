using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;

namespace ItrqTool.Tasks.GeneralDataValidationV02;

/// <summary>
/// Builds the GD v02 <see cref="ValidationPipelineProfile{T}"/> for GeneralDataValidation_v02_prev_v01.
/// Mirrors <c>GdV01Profile.Build</c> over the v02 types, with these differences:
///   - no retired text-diverged id in the catalogue: v02 has always matched across years by XrefId only
///     (<see cref="GdV02Aligner"/>);
///   - Rule 1 (mirrors RLQ-v02): HowExplanation (M) is required on an answer whose MaterialChange (L)
///     is one of <see cref="GdV02Config.MaterialChangeExplanationTriggers"/>
///     (<see cref="GdV02AnswerConditionalRequirementCell"/>);
///   - Rule 2 (mirrors RLQ-v02): every configured trigger must be in L's template DV list
///     (<see cref="ConfiguredTriggerInDvList{T}"/>);
///   - identity gate: <see cref="GdMalformedKeyCheck{T}"/>, which addresses a malformed key in the v01
///     previous response at <paramref name="previousXrefIdColumn"/> (Q) instead of the v02 column (R).
/// M has no data validation, so it has no DV role.
/// </summary>
public static class GdV02Profile
{
    public static ValidationPipelineProfile<GdV02Question> Build(
        GdV02Config config, string previousXrefIdColumn, IReadOnlySet<string>? allowedEmptyAnswers = null,
        ConsistencyRuleList? consistencyRules = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(previousXrefIdColumn);

        var gateCheck = new GdMalformedKeyCheck<GdV02Question>(config.XrefIdColumn, previousXrefIdColumn);

        // L-gate set: the sections in which column L (material-change) is a required input, keyed on
        // ExpectedName exactly as in GdV01Profile (a drifted header halts at GdSectionHeaderGate first).
        var materialChangeSections = config.Sections
            .Where(s => s.MaterialChangeRequired)
            .Select(s => s.ExpectedName)
            .ToHashSet(StringComparer.Ordinal);

        return new ValidationPipelineProfile<GdV02Question>(
            SheetName: config.SheetName,
            // Built directly from config.Sections; GD has no chapters, section names come from column D.
            Layout: new QuestionnaireLayout(
                QuestionTextColumn: config.TextColumn,
                Chapters: [],
                Sections: config.Sections
                    .Select(s => new LayoutSection(s.HeaderRow, s.FirstDataRow, s.LastDataRow, config.TextColumn))
                    .ToList()),
            RecordFactory: _ => throw new InvalidOperationException(
                "GD v02 uses GdV02QuestionParser; RecordFactory is not used"),
            DvRoles: [],
            // The section-header gate runs pre-align in the task; its descriptor is registered so the id
            // resolves and SeverityOverrides can target it. RunBaseline stays a no-op stub.
            BaselineDescriptors: [GdSectionHeaderGate.Descriptor],
            RunBaseline: (alignment, emitter) => [],
            Extensions:
            [
                // ── required-input (presence-only, per answer) ──────────────────────────
                new GdV02AnswerRequiredInputCell(
                    valueSelector:      a => a.Answer,
                    providedBySelector: a => a.ProvidedBy,
                    role:               "answer",
                    column:             config.AnswerColumn,
                    sectionGate:        GdV02PerAnswerEmit.AllSections,
                    allowedEmptyAnswers: allowedEmptyAnswers),
                new GdV02AnswerRequiredInputCell(
                    valueSelector:      a => a.MaterialChange,
                    providedBySelector: a => a.ProvidedBy,
                    role:               "material-change",
                    column:             config.MaterialChangeColumn,
                    sectionGate:        GdV02PerAnswerEmit.SectionsIn(materialChangeSections),
                    allowedEmptyAnswers: allowedEmptyAnswers,
                    missingMessage:     InputCellMessages.MaterialChangeMissing),

                // ── DV conformance (current value vs current DV, per answer) ───────────
                new GdV02AnswerConformanceCell(
                    valueSelector:       a => a.Answer,
                    dvTypeSelector:      a => a.AnswerDvType,
                    dvOperatorSelector:  a => a.AnswerDvOperator,
                    dvFormulaSelector:   a => a.AnswerDvFormula,
                    dvFormula2Selector:  a => a.AnswerDvFormula2,
                    listValuesSelector:  a => a.AnswerDvListValues,
                    providedBySelector:  a => a.ProvidedBy,
                    role:                "answer",
                    column:              config.AnswerColumn,
                    nativeSelector:      a => a.AnswerNativeValue),
                new GdV02AnswerConformanceCell(
                    valueSelector:       a => a.MaterialChange,
                    dvTypeSelector:      a => a.MaterialChangeDvType,
                    dvOperatorSelector:  a => a.MaterialChangeDvOperator,
                    dvFormulaSelector:   a => a.MaterialChangeDvFormula,
                    dvFormula2Selector:  a => a.MaterialChangeDvFormula2,
                    listValuesSelector:  a => a.MaterialChangeDvListValues,
                    providedBySelector:  a => a.ProvidedBy,
                    role:                "material-change",
                    column:              config.MaterialChangeColumn),

                // ── frozen-constraint (current DV vs template DV, per answer) ──────────
                new GdV02AnswerFrozenConstraintCell(
                    a => a.AnswerDvType, a => a.AnswerDvOperator,
                    a => a.AnswerDvFormula, a => a.AnswerDvFormula2,
                    role:   "answer-dv",
                    column: config.AnswerColumn),
                new GdV02AnswerFrozenConstraintCell(
                    a => a.MaterialChangeDvType, a => a.MaterialChangeDvOperator,
                    a => a.MaterialChangeDvFormula, a => a.MaterialChangeDvFormula2,
                    role:   "material-change-dv",
                    column: config.MaterialChangeColumn),

                // ── cross-year numeric deviation (H only; previous side = lifted v01 answer) ──
                new GdV02AnswerDeviationCell(
                    currentValueSelector:   a => a.Answer,
                    previousValueSelector:  a => a.Answer,
                    dvTypeSelector:         a => a.AnswerDvType,
                    providedBySelector:     a => a.ProvidedBy,
                    column:                 config.AnswerColumn,
                    threshold:              config.DeviationThreshold,
                    currentNativeSelector:  a => a.AnswerNativeValue,
                    previousNativeSelector: a => a.AnswerNativeValue,
                    // The material-change answer (L) is quoted where the section has one.
                    materialChangeQuestionGate: GdV02PerAnswerEmit.SectionsIn(materialChangeSections),
                    // Skip small numbers: max(|cur|, |prev|) below deviationMinimumValue is not checked.
                    minimumValue: config.DeviationMinimumValue),

                // ── explanation completeness (per explanation row, flattened across answers) ──
                // An allowed-empty answer that IS blank needs no explanation; once filled, it does.
                new ExplanationCompletenessCell<GdV02Question>(
                    q => q.Answers
                          .Where(a => !AllowedEmptyAnswerList.IsAllowedBlank(allowedEmptyAnswers, q.XrefId, a.AnswerId, a.Answer))
                          .SelectMany(a => a.Explanations.Select(r =>
                             new ExplanationRowView(r.Requested, r.Current, r.RowNumber, a.ProvidedBy, RequestedType: a.RequestedType, Key: r.FullXrefId))),
                    config.CurrentExplanationColumn,
                    // The template decides what is requested (user decision 2026-12-28).
                    templateRequestsSelector: q => q.Answers.SelectMany(a => a.Explanations)
                        .Select(r => (r.FullXrefId, r.Requested))),

                // ── within-year structure (qid grain) ────────────────────────────────
                new WithinYearStructureCheck<GdV02Question>(
                    providedBySelector:    q => q.Answers.FirstOrDefault()?.ProvidedBy,
                    requestedDataSelector: q => q.Answers.FirstOrDefault()?.RequestedType,
                    column:                config.XrefIdColumn),

                // ── answers missing from or added to a question both workbooks have ──
                new GdAnswerStructureCheck<GdV02Question>(
                    q => q.Answers.Select(a => new GdAnswerIdentityView(a.AnswerId, a.AnchorRow, a.ProvidedBy, a.RequestedType)),
                    column: config.XrefIdColumn),

                // ── auditor texts changed in the response (one finding per cell) ──────
                new QuestionTextAlteredCell<GdV02Question>(
                    textRowSelector:       q => q.TextRow,
                    providedBySelector:    q => q.Answers.FirstOrDefault()?.ProvidedBy,
                    requestedDataSelector: q => q.Answers.FirstOrDefault()?.RequestedType,
                    column:                config.TextColumn,
                    auditorColumns:        AuditorColumn.All(config.QuestionNumberColumn, config.GuidanceColumn,
                                               config.RequestedTypeColumn, config.RequestedExplanationColumn),
                    auditorRowsSelector:   q => q.Answers.SelectMany(a => a.Explanations.Select(r => new AuditorRowView(
                                               r.FullXrefId ?? "", a.AnswerId ?? "", r.RowNumber, a.ProvidedBy, a.RequestedType,
                                               AuditorColumn.Texts(r.Auditor, r.Requested))))),

                // ── Rule 1: M required when L is a configured trigger (per answer) ────
                new GdV02AnswerConditionalRequirementCell(
                    targetValueSelector:  a => a.HowExplanation,
                    triggerValueSelector: a => a.MaterialChange,
                    providedBySelector:   a => a.ProvidedBy,
                    role:                 "material-change-explanation",
                    targetColumn:         config.HowExplanationColumn,
                    triggerColumn:        config.MaterialChangeColumn,
                    triggerValues:        config.MaterialChangeExplanationTriggers),

                // ── Rule 2: the configured triggers must be in L's template DV list ───
                // The L vocabulary is read only from sections where L is a required input (unlike RLQ,
                // GD has sections without an L dropdown, whose cells may carry other lists); within
                // such a template question it is the first resolved L list among its answers. Section
                // names are safe to key on: the section-header gate has already forced SectionName ==
                // ExpectedName in all three workbooks. If template-aligned questions exist but none is
                // in an L section (e.g. every L-section qid renamed), the core primitive reports the
                // vocabulary as unresolvable (Fatal) — surfaced alongside the structure findings.
                new ConfiguredTriggerInDvList<GdV02Question>(
                    triggerDvListValuesSelector: q => materialChangeSections.Contains(q.SectionName)
                        ? q.Answers
                            .Select(a => a.MaterialChangeDvListValues)
                            .FirstOrDefault(l => l is not null)
                        : null,
                    role:                    "material-change-explanation",
                    triggerColumn:           config.MaterialChangeColumn,
                    configuredTriggerValues: config.MaterialChangeExplanationTriggers),
                // ── configured rules between numeric answers (only with a consistency-rules file) ──
                .. ConsistencyRuleCheck.For<GdV02Question>(consistencyRules, q => q.Answers.Select(a => new ConsistencyAnswerView(
                    AllowedEmptyAnswerList.AnswerKey(q.XrefId, a.AnswerId), GdV02PerAnswerEmit.CellAddress(config.AnswerColumn, a),
                    a.Answer, a.AnswerNativeValue, q.QuestionNumber, a.ProvidedBy))),
            ],
            HaltOnMalformedKeys: true,
            IdentityGateCheck: gateCheck);
    }
}
