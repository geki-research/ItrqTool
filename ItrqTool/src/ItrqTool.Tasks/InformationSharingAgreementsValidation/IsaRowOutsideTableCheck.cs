using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;   // RequestedDataParameter
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

// ── IsaRowOutsideTableCheck — content below the agreement table ──
//
// structure.row-outside-table (Structure, Warning; conservative posture: populated rows outside the
// declared range are surfaced): one finding per populated row of the CURRENT response below the table's
// last row, naming its populated cells. Such content is not validated. In the 2025 template the table
// ends at row 535 (user decision 2026-12-18: where the formatting ends), although the Date DV runs on to
// row 1000. Not an alignment check: IsaReader lists the rows, the task emits these findings after the
// pipeline. The descriptor is registered in the profile catalogue so SeverityOverrides may target it.
// Copied from GclRowOutsideTableCheck (duplicate-and-defer).
public static class IsaRowOutsideTableCheck
{
    public const string OutsideId = "structure.row-outside-table";

    public static FindingDescriptor Descriptor { get; } = new(
        OutsideId, FindingEvaluation.Warning, ValidationCheck.Structure,
        "A row below the agreement table holds content; it is outside the declared table and is not validated.");

    public static IReadOnlyList<ValidationFinding> Emit(
        IReadOnlyList<IsaRowOutsideTable> rows, int lastRow,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        string requestedDataNotApplicable = RequestedDataParameter.Default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(severityOverrides);

        var emitter = new FindingEmitter(severityOverrides, new FindingCatalogue([Descriptor]), requestedDataNotApplicable);
        return rows.Select(r => emitter.Emit(OutsideId,
                string.Join(", ", r.Cells), questionNumber: null, questionText: null,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Row {r.Row} is below the agreement table (last row {lastRow}) and holds content " +
                $"({string.Join(", ", r.Cells)}); it is not validated."))
            .ToList();
    }
}
