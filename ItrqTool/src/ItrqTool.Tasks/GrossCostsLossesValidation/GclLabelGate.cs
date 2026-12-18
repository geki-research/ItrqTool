using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Config;   // RequestedDataParameter
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.Shared;   // WhitespaceGlyphs

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclLabelGate — the GCL pre-align, fail-loud label gate ──
//
// A header-block field and the totals row are identified by their label. If a workbook does not show a
// configured label where its structure file says it is (wrong or empty label cell), the value next to
// it cannot be attributed to the field, so the task reports one Fatal finding per mismatch (current,
// then template) and HALTS — nothing else runs. The task still succeeds: this is a finding about the
// workbook. Same design as RleDomainHeaderGate.
//
// The descriptor is registered in the profile catalogue (GclV01Profile.BaselineDescriptors) so the id is
// known to SeverityOverrides even when the gate does not fire.
public static class GclLabelGate
{
    public const string MismatchId = "structure.label-mismatch";

    public static FindingDescriptor Descriptor { get; } = new(
        MismatchId, FindingEvaluation.Fatal, ValidationCheck.Structure,
        "A label cell in a workbook does not show the label configured for that row, so the value next " +
        "to it cannot be attributed to the field.");

    public static IReadOnlyList<ValidationFinding> Verify(
        IReadOnlyList<GclLabelMismatch> current,
        IReadOnlyList<GclLabelMismatch> template,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        string requestedDataNotApplicable = RequestedDataParameter.Default)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(severityOverrides);

        var emitter = new FindingEmitter(severityOverrides, new FindingCatalogue([Descriptor]), requestedDataNotApplicable);
        var findings = new List<ValidationFinding>();
        EmitFor(findings, emitter, current,  ValidationWorkbook.CurrentResponse);
        EmitFor(findings, emitter, template, ValidationWorkbook.EmptyTemplate);
        return findings;
    }

    private static void EmitFor(
        List<ValidationFinding> findings, FindingEmitter emitter,
        IReadOnlyList<GclLabelMismatch> mismatches, ValidationWorkbook workbook)
    {
        foreach (var m in mismatches)
        {
            findings.Add(emitter.Emit(MismatchId,
                m.Cell, questionNumber: null, questionText: m.ExpectedLabel,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Label in {WorkbookName(workbook)} at {m.Cell} does not match; the value next to it cannot " +
                "be attributed to the field." +
                $"\nExpected: {Visible(m.ExpectedLabel)}" +
                $"\nActual: {Visible(m.ActualLabel)}"));
        }
    }

    // Whitespace made visible (WhitespaceGlyphs): labels are compared exactly (after trimming), so a
    // double space or a no-break space inside a label must show.
    private static string Visible(string? text) =>
        string.IsNullOrEmpty(text) ? "(empty)" : WhitespaceGlyphs.Show(text);

    private static string WorkbookName(ValidationWorkbook w) => w switch
    {
        ValidationWorkbook.CurrentResponse => "the current response",
        ValidationWorkbook.EmptyTemplate   => "the empty template",
        _ => w.ToString()
    };
}
