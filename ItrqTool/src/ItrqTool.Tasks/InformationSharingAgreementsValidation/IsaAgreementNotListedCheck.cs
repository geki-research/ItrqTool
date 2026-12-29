using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;   // RequestedDataParameter
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

// ── IsaAgreementNotListedCheck — an agreement still active last year is missing this year ──
//
// cross-year.agreement-not-listed (MissingResponse, Warning; user decision 2026-12-18): an agreement
// the PREVIOUS response lists with a name and WITHOUT a date of cessation (blank, a placeholder, or content
// that is no date, such as "ongoing"; user decision 2026-12-28) was
// still active at the end of last year, so this year's response must list it again — with or without a
// cessation date. When no used row of the current response has the same name (trimmed,
// case-insensitive: IsaNames), one finding per distinct name is reported. The previous response is read
// with its own structure file, so its columns may differ from this year's.
//
// The finding has no cell of its own in the current response: it addresses this year's name column over
// the whole table (e.g. B4:B535) and its message names last year's row. Previous rows with a cessation
// date, and previous rows without a name, are not checked (validation is about the current response).
//
// Not an alignment check: it compares two whole tables by name, so the task runs it after the
// pipeline; the descriptor is registered in the profile catalogue so SeverityOverrides may target it.
public static class IsaAgreementNotListedCheck
{
    public const string NotListedId = "cross-year.agreement-not-listed";

    public static FindingDescriptor Descriptor { get; } = new(
        NotListedId, FindingEvaluation.Warning, ValidationCheck.MissingResponse,
        "An agreement listed last year without a date of cessation is not listed this year.");

    /// <param name="current">The current response's rows (read with the current structure file).</param>
    /// <param name="currentStructure">The current structure file (name column, table rows, header).</param>
    /// <param name="previous">The previous response's rows (read with the previous structure file).</param>
    /// <param name="previousStructure">The previous structure file (name and cessation columns).</param>
    public static IReadOnlyList<ValidationFinding> Emit(
        IReadOnlyList<IsaRow> current, IsaStructure currentStructure,
        IReadOnlyList<IsaRow> previous, IsaStructure previousStructure,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        string requestedDataNotApplicable = RequestedDataParameter.Default)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(currentStructure);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(previousStructure);
        ArgumentNullException.ThrowIfNull(severityOverrides);

        var curTable  = currentStructure.Table!;
        var curName   = curTable.Columns!.Name!;
        var curCol    = curName.Column!.ToUpperInvariant();
        var prvCols   = previousStructure.Table!.Columns!;
        var prvName   = prvCols.Name!.Column!.ToUpperInvariant();
        var prvCease  = prvCols.CessationDate!.Column!.ToUpperInvariant();

        var listed = current
            .Where(r => r.IsUsed)
            .Select(r => IsaNames.Of(r.Cell(curCol)))
            .OfType<string>()
            .ToHashSet(IsaNames.Comparer);

        var emitter = new FindingEmitter(severityOverrides, new FindingCatalogue([Descriptor]), requestedDataNotApplicable);
        var address = $"{curCol}{curTable.FirstRow}:{curCol}{curTable.LastRow}";
        var reported = new HashSet<string>(IsaNames.Comparer);
        var findings = new List<ValidationFinding>();
        foreach (var row in previous.Where(r => r.IsUsed).OrderBy(r => r.RowNumber))
        {
            var name = IsaNames.Of(row.Cell(prvName));
            if (name is null || IsaDateOrderCheck.HoldsDate(row.Cell(prvCease)))
                continue;
            // The table's own header row, read as data because the workbook does not fit its structure file (which
            // the structure gate reports): no agreement.
            if (string.Equals(row.Cell(prvCease)?.Text?.Trim(), prvCols.CessationDate.Header!.Trim(), StringComparison.Ordinal))
                continue;
            if (listed.Contains(name) || !reported.Add(name))
                continue;

            findings.Add(emitter.Emit(NotListedId,
                address, questionNumber: null, questionText: curName.Header,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Agreement '{name}' is listed in last year's response ({prvName}{row.RowNumber}) without a " +
                $"date of cessation, but is not listed in this year's table ({address})."));
        }
        return findings;
    }
}
