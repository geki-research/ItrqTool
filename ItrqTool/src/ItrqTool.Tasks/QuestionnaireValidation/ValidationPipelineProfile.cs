namespace ItrqTool.Tasks.QuestionnaireValidation;

using ItrqTool.Domain;                                   // IExcelStructureReader, ExcelCellStructure
using ItrqTool.Domain.Validation;                        // ValidationFinding, FindingEvaluation
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;  // AlignmentResult<T>, IAlignmentIdentity
using ItrqTool.Tasks.QuestionnaireValidation.Checks;     // IExtensionCheck<T>
using ItrqTool.Tasks.QuestionnaireValidation.Config;     // RequestedDataParameter
using ItrqTool.Tasks.QuestionnaireValidation.Findings;   // FindingDescriptor, FindingEmitter
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;    // QuestionnaireLayout, QuestionRowContext

// The version-specific composition the generic pipeline cannot know itself. Built by the
// per-version task (chunk G) from its typed config. Carries NO reader, NO SeverityOverrides,
// NO TaskType/output path. The baseline is bridged via descriptors + a runner delegate so the
// generic pipeline never references ClqBaselineFindings / ClqBaselineRoleMap / IClqBaselineConfig.
public sealed record ValidationPipelineProfile<T>(
    string SheetName,
    QuestionnaireLayout Layout,
    Func<QuestionRowContext, T> RecordFactory,
    IReadOnlyList<(string Column, Func<T, ExcelCellStructure, T> ApplyDv)> DvRoles,
    IReadOnlyList<FindingDescriptor> BaselineDescriptors,
    Func<AlignmentResult<T>, FindingEmitter, IReadOnlyList<ValidationFinding>> RunBaseline,
    IReadOnlyList<IExtensionCheck<T>> Extensions,
    // ── identity-integrity gate (opt-in) ──
    // When HaltOnMalformedKeys is true AND alignment surfaces any malformed XrefId key,
    // the pipeline emits ONLY IdentityGateCheck's findings, marks the run halted, and
    // returns WITHOUT running baseline/extension checks. Both default to off so existing
    // profiles (CLQ v01/v02) are byte-identical; RLQ-v01 opts in and supplies a
    // pre-constructed MalformedKeyCheck as the gate check.
    bool HaltOnMalformedKeys = false,
    IExtensionCheck<T>? IdentityGateCheck = null,
    // The RequestedData text of findings the requested data does not apply to (the task's
    // requestedDataNotApplicable node parameter); handed to the pipeline's FindingEmitter.
    string RequestedDataNotApplicable = RequestedDataParameter.Default,
    // How RunFromParsed(Gated) matches current and previous questions: true = by XrefId only
    // (XrefIdOnlyAligner; all CLQ and RLQ profiles, PO decisions 2026-12-21), false = AlignmentEngine's text-and-key
    // matching (no shipped profile). Profiles that enter pre-aligned (RunFromAlignedGated) are not affected.
    bool CrossYearByXrefIdOnly = false,
    // CLQ: the XrefId column, so that a row whose question text was emptied but which still has its id is a
    // question (user decision 2026-12-28). null = a row without question text is skipped.
    string? QuestionIdColumn = null
) where T : class, IAlignmentIdentity;
