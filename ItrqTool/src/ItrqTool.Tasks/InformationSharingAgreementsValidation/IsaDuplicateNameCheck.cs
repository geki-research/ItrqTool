using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

// ── IsaDuplicateNameCheck — an agreement name is entered twice ──
//
// input-cell.name.duplicate (SanityCheck, Error; user decision 2026-12-18): among the used rows the
// check sees, every row whose name repeats an earlier row's name is reported; the message names the
// first row. Names compare trimmed and case-insensitively (IsaNames.Comparer — the same rule the
// cross-year check matches by). Missing names are skipped (input-cell.name.missing reports them).
public sealed class IsaDuplicateNameCheck : IExtensionCheck<IsaRow>
{
    public const string DuplicateId = "input-cell.name.duplicate";

    private readonly string _column;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public IsaDuplicateNameCheck(string column)
    {
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _descriptors =
        [
            new FindingDescriptor(DuplicateId, FindingEvaluation.Error, ValidationCheck.SanityCheck,
                "The agreement name is already used in another row of the table."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<IsaRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var firstRowOf = new Dictionary<string, int>(IsaNames.Comparer);
        var findings = new List<ValidationFinding>();
        foreach (var cur in alignment.Aligned.Select(a => a.Current)
                     .Where(r => r.IsUsed)
                     .OrderBy(r => r.RowNumber))
        {
            var name = IsaNames.Of(cur.Cell(_column));
            if (name is null)
                continue;
            if (firstRowOf.TryAdd(name, cur.RowNumber))
                continue;

            var address = $"{_column}{cur.RowNumber}";
            findings.Add(emitter.Emit(DuplicateId,
                address, cur.QuestionNumber, cur.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Agreement name '{name}' at {address} is already used at {_column}{firstRowOf[name]}."));
        }
        return findings;
    }
}

/// <summary>
/// How ISA compares agreement names (user decision 2026-12-18): trimmed, case-insensitive. Used by the
/// duplicate check and the cross-year "agreement not listed" check.
/// </summary>
public static class IsaNames
{
    /// <summary>Case-insensitive (ordinal) comparer for names already trimmed by <see cref="Of"/>.</summary>
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>The trimmed name a cell provides; null when blank or a placeholder.</summary>
    public static string? Of(IsaCell? cell)
    {
        var name = cell?.Value?.Trim();
        return string.IsNullOrEmpty(name) ? null : name;
    }
}
