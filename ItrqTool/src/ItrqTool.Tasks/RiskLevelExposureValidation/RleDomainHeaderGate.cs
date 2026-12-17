using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Config;   // RequestedDataParameter
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.Shared;   // WhitespaceGlyphs

namespace ItrqTool.Tasks.RiskLevelExposureValidation;

// ── RleDomainHeaderGate — the RLE pre-align, fail-loud domain-name gate ──
//
// A domain is identified by its name. If a workbook does not show a configured domain's name where its
// structure file says it is (wrong or empty name cell), its answer row cannot be attributed to that
// domain, so the task reports one Fatal finding per mismatch (current, then template, then previous)
// and HALTS — nothing else runs. The task still succeeds: this is a finding about the workbook.
//
// The descriptor is registered in the profile catalogue (RleV01Profile.BaselineDescriptors) so the id
// is known to SeverityOverrides even when the gate does not fire. Same design as GdSectionHeaderGate.
// Message: one sentence, then an Expected and an Actual line with whitespace shown as glyphs.
public static class RleDomainHeaderGate
{
    public const string MismatchId = "structure.domain-header-mismatch";

    public static FindingDescriptor Descriptor { get; } = new(
        MismatchId, FindingEvaluation.Fatal, ValidationCheck.Structure,
        "A domain's name cell in a workbook does not show the domain configured for that row, so its " +
        "answers cannot be attributed to the domain.");

    public static IReadOnlyList<ValidationFinding> Verify(
        IReadOnlyList<RleDomainHeaderMismatch> current,
        IReadOnlyList<RleDomainHeaderMismatch> template,
        IReadOnlyList<RleDomainHeaderMismatch> previous,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        string requestedDataNotApplicable = RequestedDataParameter.Default)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(severityOverrides);

        var emitter = new FindingEmitter(severityOverrides, new FindingCatalogue([Descriptor]), requestedDataNotApplicable);
        var findings = new List<ValidationFinding>();
        EmitFor(findings, emitter, current,  ValidationWorkbook.CurrentResponse);
        EmitFor(findings, emitter, template, ValidationWorkbook.EmptyTemplate);
        EmitFor(findings, emitter, previous, ValidationWorkbook.PreviousResponse);
        return findings;
    }

    private static void EmitFor(
        List<ValidationFinding> findings, FindingEmitter emitter,
        IReadOnlyList<RleDomainHeaderMismatch> mismatches, ValidationWorkbook workbook)
    {
        foreach (var m in mismatches)
        {
            var cell = $"{m.NameColumn}{m.Row}";
            findings.Add(emitter.Emit(MismatchId,
                cell, questionNumber: null, questionText: m.ExpectedName, requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Domain name in {WorkbookName(workbook)} at {cell} does not match; its answers cannot be " +
                "attributed to the domain." +
                $"\nExpected: {Visible(m.ExpectedName)}" +
                $"\nActual: {Visible(m.ActualName)}"));
        }
    }

    // Whitespace made visible (WhitespaceGlyphs): names are compared exactly (after trimming), so a
    // double space or a no-break space inside a name must show.
    private static string Visible(string? text) =>
        string.IsNullOrEmpty(text) ? "(empty)" : WhitespaceGlyphs.Show(text);

    private static string WorkbookName(ValidationWorkbook w) => w switch
    {
        ValidationWorkbook.CurrentResponse  => "the current response",
        ValidationWorkbook.EmptyTemplate    => "the empty template",
        ValidationWorkbook.PreviousResponse => "the previous response",
        _ => w.ToString()
    };
}
