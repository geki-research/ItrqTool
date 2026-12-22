using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclDuplicateIncidentEntityCheck — an incident is listed twice for the same affected entity (v02) ──
//
// input-cell.fe-incident-reference.duplicate (SanityCheck, Error; user decision 2026-12-22): an aggregated
// report may cover several affected financial entities, so one incident may take several rows — one per
// affected entity. A row is a duplicate when BOTH its incident reference (the financial entity's code)
// and its affected entity's LEI repeat an earlier used row's; every such later row is reported at its
// reference cell, and the message names the first row. Both values compare trimmed and case-insensitively
// (conservative, like v01's GclDuplicateReferenceCheck). A row missing either value is skipped: the
// missing cell has its own finding.
public sealed class GclDuplicateIncidentEntityCheck : IExtensionCheck<GclRow>
{
    public const string DuplicateId = "input-cell.fe-incident-reference.duplicate";

    private readonly string _referenceColumn;
    private readonly string _leiColumn;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    /// <param name="referenceColumn">The incident reference column (the cell the finding addresses).</param>
    /// <param name="leiColumn">The affected entity's LEI column.</param>
    public GclDuplicateIncidentEntityCheck(string referenceColumn, string leiColumn)
    {
        if (string.IsNullOrWhiteSpace(referenceColumn))
            throw new ArgumentException("referenceColumn must be non-empty.", nameof(referenceColumn));
        if (string.IsNullOrWhiteSpace(leiColumn))
            throw new ArgumentException("leiColumn must be non-empty.", nameof(leiColumn));
        _referenceColumn = referenceColumn;
        _leiColumn = leiColumn;
        _descriptors =
        [
            new FindingDescriptor(DuplicateId, FindingEvaluation.Error, ValidationCheck.SanityCheck,
                "The incident is already listed in another row of the table for the same affected entity."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var firstRowOf = new Dictionary<(string Reference, string Lei), int>(PairComparer.Instance);
        var findings = new List<ValidationFinding>();
        foreach (var cur in alignment.Aligned.Select(a => a.Current)
                     .Where(r => r.Kind == GclRowKind.Incident && r.IsUsed)
                     .OrderBy(r => r.RowNumber))
        {
            var reference = cur.Cell(_referenceColumn)?.Value?.Trim();
            var lei = cur.Cell(_leiColumn)?.Value?.Trim();
            if (string.IsNullOrEmpty(reference) || string.IsNullOrEmpty(lei))
                continue;
            if (firstRowOf.TryAdd((reference, lei), cur.RowNumber))
                continue;

            var address = $"{_referenceColumn}{cur.RowNumber}";
            findings.Add(emitter.Emit(DuplicateId,
                address, cur.QuestionNumber, cur.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Incident reference '{reference}' for affected entity '{lei}' at {address} is already listed " +
                $"in row {firstRowOf[(reference, lei)]}."));
        }
        return findings;
    }

    private sealed class PairComparer : IEqualityComparer<(string Reference, string Lei)>
    {
        public static readonly PairComparer Instance = new();

        public bool Equals((string Reference, string Lei) x, (string Reference, string Lei) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.Reference, y.Reference) &&
            StringComparer.OrdinalIgnoreCase.Equals(x.Lei, y.Lei);

        public int GetHashCode((string Reference, string Lei) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Reference),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Lei));
    }
}
