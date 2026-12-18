using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;   // RequestedDataParameter
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclRowOutsideTableCheck — content below the incident table ──
//
// structure.row-outside-table (Structure, Warning; conservative posture: populated rows outside the
// declared range are surfaced): one finding per populated row of the CURRENT response below the table's
// last row, naming its populated cells. Such content is not validated — e.g. incidents entered below a
// full table. Not an alignment check: GclReader lists the rows, the task emits these findings after the
// pipeline. The descriptor is registered in the profile catalogue so SeverityOverrides may target it.
public static class GclRowOutsideTableCheck
{
    public const string OutsideId = "structure.row-outside-table";

    public static FindingDescriptor Descriptor { get; } = new(
        OutsideId, FindingEvaluation.Warning, ValidationCheck.Structure,
        "A row below the incident table holds content; it is outside the declared table and is not validated.");

    public static IReadOnlyList<ValidationFinding> Emit(
        IReadOnlyList<GclRowOutsideTable> rows, int lastRow,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        string requestedDataNotApplicable = RequestedDataParameter.Default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(severityOverrides);

        var emitter = new FindingEmitter(severityOverrides, new FindingCatalogue([Descriptor]), requestedDataNotApplicable);
        return rows.Select(r => emitter.Emit(OutsideId,
                string.Join(", ", r.Cells), questionNumber: null, questionText: null,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Row {r.Row} is below the incident table (last row {lastRow}) and holds content " +
                $"({string.Join(", ", r.Cells)}); it is not validated."))
            .ToList();
    }
}
