using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclDuplicateReferenceCheck — an incident reference number is entered twice ──
//
// input-cell.incident-reference.duplicate (SanityCheck, Error; user decision 2026-12-18): among the used
// incident rows, every row whose reference repeats an earlier row's reference is reported; the message
// names the first row. References compare trimmed and case-insensitively (conservative: "INC-1" and
// "inc-1" are the same incident far more likely than two incidents). Missing references are skipped.
public sealed class GclDuplicateReferenceCheck : IExtensionCheck<GclRow>
{
    public const string DuplicateId = "input-cell.incident-reference.duplicate";

    private readonly string _column;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GclDuplicateReferenceCheck(string column)
    {
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _descriptors =
        [
            new FindingDescriptor(DuplicateId, FindingEvaluation.Error, ValidationCheck.SanityCheck,
                "The incident reference number is already used in another row of the table."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var firstRowOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var findings = new List<ValidationFinding>();
        foreach (var cur in alignment.Aligned.Select(a => a.Current)
                     .Where(r => r.Kind == GclRowKind.Incident && r.IsUsed)
                     .OrderBy(r => r.RowNumber))
        {
            var reference = cur.Cell(_column)?.Value?.Trim();
            if (string.IsNullOrEmpty(reference))
                continue;
            if (firstRowOf.TryAdd(reference, cur.RowNumber))
                continue;

            var address = $"{_column}{cur.RowNumber}";
            findings.Add(emitter.Emit(DuplicateId,
                address, cur.QuestionNumber, cur.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Incident reference '{reference}' at {address} is already used at {_column}{firstRowOf[reference]}."));
        }
        return findings;
    }
}
