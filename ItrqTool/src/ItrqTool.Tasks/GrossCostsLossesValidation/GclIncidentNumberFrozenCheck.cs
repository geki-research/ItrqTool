using System.Globalization;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclIncidentNumberFrozenCheck — the pre-filled incident number was changed ──
//
// frozen-value.incident-number.changed (FrozenValue, Error; user decision 2026-12-18): the template numbers
// the table rows (B10 = 1 … B1090 = 1081). Every table row — used or not — whose number differs from
// the template's (trimmed text, Ordinal; an emptied cell counts) is reported. Neighbouring rows are ONE
// finding (user decision 2026-12-29): deleting or inserting a table row shifts every number below it, and
// over a thousand findings would bury the rest of the checklist. The message says how the numbers are shifted, or,
// when they follow no pattern (a sorted table), lists the first ones.
public sealed class GclIncidentNumberFrozenCheck : IExtensionCheck<GclRow>
{
    public const string ChangedId = "frozen-value.incident-number.changed";

    private const int MaxListed = 10;    // changed numbers listed one by one
    private const int MaxRuns = 5;       // runs described ("each number is 1 higher")
    private const int MinRunRows = 3;    // fewer rows with the same shift are no pattern

    private readonly string _column;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GclIncidentNumberFrozenCheck(string column)
    {
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _descriptors =
        [
            new FindingDescriptor(ChangedId, FindingEvaluation.Error, ValidationCheck.FrozenValue,
                "The pre-filled incident number differs from the empty template."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var changed = new List<Change>();
        foreach (var aq in alignment.Aligned)
        {
            if (aq.WithinYear != WithinYearJoin.JoinedByXrefId || aq.Current.Kind != GclRowKind.Incident)
                continue;

            var actual = aq.Current.Number?.Trim();
            var expected = aq.TemplateMatch!.Number?.Trim();
            if (string.Equals(actual, expected, StringComparison.Ordinal))
                continue;

            changed.Add(new Change(aq.Current.RowNumber, expected, actual, aq.Current.QuestionText));
        }

        return Split(changed.OrderBy(c => c.Row), (previous, next) => next.Row == previous.Row + 1)
            .Select(block => block.Count == 1 ? One(block[0], emitter) : Several(block, emitter))
            .ToList();
    }

    private sealed record Change(int Row, string? Expected, string? Actual, string QuestionText)
    {
        /// <summary>How far the number is off; null when one of the two is no whole number.</summary>
        public long? Shift => Whole(Actual) - Whole(Expected);

        // An int, so that the difference can't overflow.
        private static long? Whole(string? text) =>
            int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    private ValidationFinding One(Change c, FindingEmitter emitter)
    {
        var address = $"{_column}{c.Row}";
        return emitter.Emit(ChangedId,
            address, c.Expected, c.QuestionText,
            requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
            $"Incident number at {address} differs from the template. Expected (template): {Show(c.Expected)}. " +
            $"Actual (response): {Show(c.Actual)}.");
    }

    private ValidationFinding Several(IReadOnlyList<Change> block, FindingEmitter emitter)
    {
        var address = Range(block);
        return emitter.Emit(ChangedId,
            address, $"{block[0].Expected}–{block[^1].Expected}", block[0].QuestionText,
            requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
            $"The incident numbers in {address} ({block.Count} rows) differ from the template. {Describe(block)}.");
    }

    private string Describe(IReadOnlyList<Change> block)
    {
        // Neighbouring rows that are empty, or off by the same number.
        var runs = Split(block, (previous, next) =>
            string.IsNullOrEmpty(previous.Actual) ? string.IsNullOrEmpty(next.Actual)
                : previous.Shift is not null && previous.Shift == next.Shift).ToList();
        if (runs.Count > MaxRuns || !runs.Exists(r => r.Count >= MinRunRows))
        {
            var listed = string.Join("; ", block.Take(MaxListed)
                .Select(c => $"{_column}{c.Row}: {Show(c.Actual)} instead of {Show(c.Expected)}"));
            return block.Count > MaxListed ? $"{listed}; and {block.Count - MaxListed} more" : listed;
        }

        var text = string.Join("; ", runs.Select(r => $"{Range(r)}: {DescribeRun(r)}"));
        // A deleted row pulls the higher numbers up, an inserted one pushes the lower ones down.
        var shifts = runs.Where(r => r.Count >= MinRunRows && r[0].Shift is not null).Select(r => r[0].Shift!.Value).ToList();
        if (shifts.Count == 0)
            return text;
        var cause = shifts.TrueForAll(s => s > 0) ? "deleted" : shifts.TrueForAll(s => s < 0) ? "inserted" : "deleted and inserted";
        var one = shifts.TrueForAll(s => Math.Abs(s) == 1) && cause != "deleted and inserted";
        return $"{text}. {(one ? "A table row was" : "Table rows were")} probably {cause}";
    }

    private static string DescribeRun(IReadOnlyList<Change> run)
    {
        if (string.IsNullOrEmpty(run[0].Actual))
            return "empty";
        if (run[0].Shift is not { } shift)
            return $"{Show(run[0].Actual)} instead of {Show(run[0].Expected)}";
        var by = $"{Math.Abs(shift).ToString(CultureInfo.InvariantCulture)} {(shift > 0 ? "higher" : "lower")}";
        return run.Count == 1 ? $"the number is {by}" : $"each number is {by}";
    }

    private string Range(IReadOnlyList<Change> rows) =>
        rows.Count == 1 ? $"{_column}{rows[0].Row}" : $"{_column}{rows[0].Row}:{_column}{rows[^1].Row}";

    // Groups of neighbours that belong together.
    private static IEnumerable<IReadOnlyList<Change>> Split(IEnumerable<Change> rows, Func<Change, Change, bool> together)
    {
        var group = new List<Change>();
        foreach (var row in rows)
        {
            if (group.Count > 0 && !together(group[^1], row))
            {
                yield return group;
                group = [];
            }
            group.Add(row);
        }
        if (group.Count > 0)
            yield return group;
    }

    private static string Show(string? text) => string.IsNullOrEmpty(text) ? "(empty)" : text;
}
