using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;  // ValidationWorkbook
using ItrqTool.Tasks.QuestionnaireValidation.Findings;   // FindingDescriptor, FindingCatalogue, FindingEmitter

namespace ItrqTool.Tasks.QuestionnaireStructure;

/// <summary>
/// The section-header stop of the questionnaire validations (CLQ, RLQ, GD). It runs before the questions are
/// aligned: when a declared chapter or section header of any of the three workbooks is empty or holds another
/// name, the declared rows do not fit that sheet, so the report holds these findings only and is marked halted
/// (user decision 2026-12-28). The run stops whatever severity an override gives the finding.
/// <para>The descriptor joins each profile's baseline descriptors, so <c>severityOverrides</c> accepts the id.</para>
/// </summary>
public static class SectionHeaderGate
{
    public const string MismatchId = "structure.section-header-mismatch";

    public static FindingDescriptor Descriptor { get; } = new(
        MismatchId, FindingEvaluation.Fatal, ValidationCheck.Structure,
        "A declared section's header text in a workbook does not match its expected name, so the " +
        "section cannot be reliably anchored within or across years.");

    /// <summary>One workbook's rows with the headers its own structure file declares.</summary>
    public sealed record Sheet(
        IReadOnlyList<ExcelRowStructure> Rows, string NameColumn, IReadOnlyList<StructureNameExpectation> Expected);

    /// <summary>
    /// Compares every declared header (<see cref="StructureNameCheck"/>; extra spaces do not count) and returns
    /// one finding per mismatch: current response, empty template, previous response; row order within each.
    /// </summary>
    public static IReadOnlyList<ValidationFinding> Verify(
        Sheet current, Sheet template, Sheet previous,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides, string requestedDataNotApplicable)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(previous);
        static IReadOnlyList<StructureNameMismatch> Check(Sheet s) =>
            StructureNameCheck.Verify(s.Rows, s.NameColumn, s.Expected);
        return Emit(Check(current), Check(template), Check(previous), severityOverrides, requestedDataNotApplicable);
    }

    /// <summary>The findings for mismatches already detected (GD finds them while parsing).</summary>
    public static IReadOnlyList<ValidationFinding> Emit(
        IReadOnlyList<StructureNameMismatch> current,
        IReadOnlyList<StructureNameMismatch> template,
        IReadOnlyList<StructureNameMismatch> previous,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides, string requestedDataNotApplicable)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(severityOverrides);

        var emitter = new FindingEmitter(severityOverrides, new FindingCatalogue([Descriptor]), requestedDataNotApplicable);
        return
        [
            .. current.Select(m => Finding(emitter, m, ValidationWorkbook.CurrentResponse)),
            .. template.Select(m => Finding(emitter, m, ValidationWorkbook.EmptyTemplate)),
            .. previous.Select(m => Finding(emitter, m, ValidationWorkbook.PreviousResponse)),
        ];
    }

    private static ValidationFinding Finding(FindingEmitter emitter, StructureNameMismatch m, ValidationWorkbook workbook)
    {
        var actual = m.ActualName is null ? "blank" : $"'{m.ActualName}'";
        var kind = char.ToUpperInvariant(m.Kind[0]) + m.Kind[1..];
        return emitter.Emit(MismatchId,
            m.Cell, questionNumber: null, questionText: null, requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
            $"{kind} header in {WorkbookName(workbook)} at {m.Cell} is {actual}; expected " +
            $"'{m.ExpectedName}'. The {m.Kind} cannot be reliably anchored.");
    }

    private static string WorkbookName(ValidationWorkbook w) => w switch
    {
        ValidationWorkbook.CurrentResponse  => "the current response",
        ValidationWorkbook.EmptyTemplate    => "the empty template",
        ValidationWorkbook.PreviousResponse => "the previous response",
        _ => w.ToString()
    };
}
