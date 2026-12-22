using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclRequiredCell — a required GCL input cell is empty or still holds a placeholder ──
//
// input-cell.{role}.missing (MissingResponse, Error), one per row the check sees (GclScoped picks the
// rows). Same id and severity as the core RequiredInputCellAnyValue; a GCL-local check because the
// message must name a placeholder left in the cell (placeholder rule, user decision 2026-12-18: text
// starting with '<' or ending with '>' counts as missing). "0" is a value, never missing.
public sealed class GclRequiredCell : IExtensionCheck<GclRow>
{
    /// <summary>Message of a blank required cell (same text as RLE's missing findings).</summary>
    public const string MissingData = "Missing data.";

    private readonly string _column;
    private readonly string _missingId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GclRequiredCell(string role, string column, FindingEvaluation missingDefault = FindingEvaluation.Error)
    {
        if (string.IsNullOrWhiteSpace(role))   throw new ArgumentException("role must be non-empty.",   nameof(role));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _missingId = $"input-cell.{role}.missing";
        _descriptors =
        [
            new FindingDescriptor(_missingId, missingDefault, ValidationCheck.MissingResponse,
                "A required input cell is empty or still holds a placeholder; the value was not provided."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned)
        {
            var cur = aq.Current;
            var cell = cur.Cell(_column);
            if (cell?.Value is not null)
                continue;

            // The cell's own address: a v02 total may sit on another row than the totals label.
            var address = cell?.Address ?? $"{_column}{cur.RowNumber}";
            findings.Add(emitter.Emit(_missingId,
                address, cur.QuestionNumber, cur.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                cell is { IsPlaceholder: true }
                    ? $"Missing data: the placeholder '{cell.Text!.Trim()}' was not replaced."
                    : MissingData));
        }
        return findings;
    }
}
