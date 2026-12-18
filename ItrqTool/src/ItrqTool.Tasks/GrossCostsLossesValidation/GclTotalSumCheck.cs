using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclTotalSumCheck — a total must equal the sum of the incident rows ──
//
// sanity.{role}.sum-mismatch (SanityCheck, Error; user decision 2026-12-18): the total in the totals row
// (E7 / F7) differs from the sum of the same column over the USED incident rows by more than
// Tolerance (the amounts are shown with two decimals). An empty table sums to 0, so its totals must be
// 0. Skipped when the total, or any used row's amount, is missing or not a number — those cells have
// their own findings and the sum would be meaningless.
public sealed class GclTotalSumCheck : IExtensionCheck<GclRow>
{
    public const double Tolerance = 0.005;

    private readonly string _column;
    private readonly string _rangeText;
    private readonly string _id;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    /// <param name="role">The total's role, e.g. <c>total-gross-costs</c>.</param>
    /// <param name="column">The amount column (the total and the incident amounts).</param>
    /// <param name="firstRow">The table's first row (for the message).</param>
    /// <param name="lastRow">The table's last row (for the message).</param>
    public GclTotalSumCheck(string role, string column, int firstRow, int lastRow)
    {
        if (string.IsNullOrWhiteSpace(role))   throw new ArgumentException("role must be non-empty.",   nameof(role));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _rangeText = $"{column}{firstRow}:{column}{lastRow}";
        _id = $"sanity.{role}.sum-mismatch";
        _descriptors =
        [
            new FindingDescriptor(_id, FindingEvaluation.Error, ValidationCheck.SanityCheck,
                "The total does not equal the sum of the incident rows."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var totalsRow = alignment.Aligned.Select(a => a.Current).FirstOrDefault(r => r.Kind == GclRowKind.Totals);
        if (totalsRow is null)
            return [];
        var total = GclNumberCell.Number(Valued(totalsRow.Cell(_column)));
        if (total is null)
            return [];

        double sum = 0;
        foreach (var row in alignment.Aligned.Select(a => a.Current)
                     .Where(r => r.Kind == GclRowKind.Incident && r.IsUsed))
        {
            var amount = GclNumberCell.Number(Valued(row.Cell(_column)));
            if (amount is null)
                return [];
            sum += amount.Value;
        }

        if (Math.Abs(total.Value - sum) <= Tolerance)
            return [];

        var address = $"{_column}{totalsRow.RowNumber}";
        return
        [
            emitter.Emit(_id,
                address, totalsRow.QuestionNumber, totalsRow.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Total at {address} ({GclNumberCell.Format(total.Value)}) does not equal the sum of the " +
                $"incident rows {_rangeText} ({GclNumberCell.Format(Math.Round(sum, 10))})."),
        ];
    }

    // A placeholder or blank cell has no value.
    private static GclCell? Valued(GclCell? cell) => cell?.Value is null ? null : cell;
}
