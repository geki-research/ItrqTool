using System.Globalization;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclNumberCell — an amount cell must hold a number that is not below 0 ──
//
// The template has no data validation on the amount cells (totals and the incident gross costs and
// recoveries), so this is a GCL sanity check (user decision 2026-12-18):
//   input-cell.{role}.not-numeric — the cell holds something other than a number (e.g. text that looks
//                                   like a number: stored as text, not as a number);
//   input-cell.{role}.negative    — the number is below 0. 0 is allowed.
// The number is the cell's native value (a double), never re-parsed from the rendered text. A blank or
// placeholder cell is skipped: that is input-cell.{role}.missing.
public sealed class GclNumberCell : IExtensionCheck<GclRow>
{
    private readonly string _column;
    private readonly string _notNumericId;
    private readonly string _negativeId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GclNumberCell(string role, string column)
    {
        if (string.IsNullOrWhiteSpace(role))   throw new ArgumentException("role must be non-empty.",   nameof(role));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _notNumericId = $"input-cell.{role}.not-numeric";
        _negativeId   = $"input-cell.{role}.negative";
        _descriptors =
        [
            new FindingDescriptor(_notNumericId, FindingEvaluation.Error, ValidationCheck.SanityCheck,
                "The cell must hold a number; it holds something else."),
            new FindingDescriptor(_negativeId, FindingEvaluation.Error, ValidationCheck.SanityCheck,
                "The amount must not be below 0."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    /// <summary>The cell's number, or null when it holds no finite number.</summary>
    public static double? Number(GclCell? cell) =>
        cell?.NativeValue is double d && double.IsFinite(d) ? d : null;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned)
        {
            var cur = aq.Current;
            var cell = cur.Cell(_column);
            if (cell?.Value is null)
                continue;

            // The cell's own address: a v02 total may sit on another row than the totals label.
            var address = cell?.Address ?? $"{_column}{cur.RowNumber}";
            var number = Number(cell);
            if (number is null)
                findings.Add(emitter.Emit(_notNumericId,
                    address, cur.QuestionNumber, cur.QuestionText,
                    requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                    $"Value '{cell.Text!.Trim()}' at {address} is not a number."));
            else if (number < 0)
                findings.Add(emitter.Emit(_negativeId,
                    address, cur.QuestionNumber, cur.QuestionText,
                    requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                    $"Value {Format(number.Value)} at {address} is below 0."));
        }
        return findings;
    }

    public static string Format(double value) => value.ToString("0.##########", CultureInfo.InvariantCulture);
}
