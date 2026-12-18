using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclRowGapCheck — incidents are not entered from the first table row without gaps ──
//
// structure.incident-row-gap (Structure, Warning; user decision 2026-12-18): a used incident row that
// follows one or more empty table rows — including empty rows at the top of the table — is reported
// once, at its number cell. The incident itself is still checked; the warning asks whether the empty
// rows hide something (e.g. a deleted incident).
public sealed class GclRowGapCheck : IExtensionCheck<GclRow>
{
    public const string GapId = "structure.incident-row-gap";

    private readonly string _column;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    /// <param name="column">The incident-number column (the cell the finding addresses).</param>
    public GclRowGapCheck(string column)
    {
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _descriptors =
        [
            new FindingDescriptor(GapId, FindingEvaluation.Warning, ValidationCheck.Structure,
                "An incident row follows empty table rows; incidents are expected from the first table row without gaps."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        int? emptyFrom = null;
        foreach (var cur in alignment.Aligned.Select(a => a.Current)
                     .Where(r => r.Kind == GclRowKind.Incident)
                     .OrderBy(r => r.RowNumber))
        {
            if (!cur.IsUsed)
            {
                emptyFrom ??= cur.RowNumber;
                continue;
            }
            if (emptyFrom is { } from)
            {
                var to = cur.RowNumber - 1;
                var empty = from == to ? $"row {from}" : $"rows {from}–{to}";
                var address = $"{_column}{cur.RowNumber}";
                findings.Add(emitter.Emit(GapId,
                    address, cur.QuestionNumber, cur.QuestionText,
                    requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                    $"Incident row {cur.RowNumber} follows empty table {empty}."));
            }
            emptyFrom = null;
        }
        return findings;
    }
}
