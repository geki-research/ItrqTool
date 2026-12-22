using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclLeiFormatCheck — the affected entity's LEI is not a well-formed LEI (v02) ──
//
// input-cell.affected-entity-lei.invalid (SanityCheck, Warning; user decision 2026-12-22): an LEI
// (ISO 17442) is 20 characters, letters A–Z and digits 0–9, the last two being check digits: with every
// letter replaced by its number (A = 10 … Z = 35) the whole code, read as a number, leaves remainder 1
// when divided by 97 (ISO 7064 MOD 97-10). The value is trimmed and case is ignored. One finding per
// used row whose LEI fails, naming the first rule it fails (length, characters, check digits). A blank
// or placeholder cell is skipped: that is input-cell.affected-entity-lei.missing.
public sealed class GclLeiFormatCheck : IExtensionCheck<GclRow>
{
    public const string InvalidId = "input-cell.affected-entity-lei.invalid";
    public const int Length = 20;

    private readonly string _column;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GclLeiFormatCheck(string column)
    {
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _descriptors =
        [
            new FindingDescriptor(InvalidId, FindingEvaluation.Warning, ValidationCheck.SanityCheck,
                "The LEI is not a well-formed LEI (ISO 17442: 20 letters and digits with valid check digits)."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    /// <summary>Why <paramref name="lei"/> (already trimmed) is not a well-formed LEI; null when it is one.</summary>
    public static string? Problem(string lei)
    {
        ArgumentNullException.ThrowIfNull(lei);
        if (lei.Length != Length)
            return $"has {lei.Length} character{(lei.Length == 1 ? "" : "s")}; an LEI has {Length}";
        var upper = lei.ToUpperInvariant();
        if (!upper.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9'))
            return "holds characters other than the letters A–Z and the digits 0–9";
        if (!char.IsAsciiDigit(upper[^2]) || !char.IsAsciiDigit(upper[^1]) || Mod97(upper) != 1)
            return "fails the check digits (ISO 17442, MOD 97-10)";
        return null;
    }

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned)
        {
            var cur = aq.Current;
            var lei = cur.Cell(_column)?.Value?.Trim();
            if (string.IsNullOrEmpty(lei) || Problem(lei) is not { } problem)
                continue;

            var address = $"{_column}{cur.RowNumber}";
            findings.Add(emitter.Emit(InvalidId,
                address, cur.QuestionNumber, cur.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"LEI '{lei}' at {address} {problem}."));
        }
        return findings;
    }

    // The remainder of the code read as a number (letters as two digits, A = 10 … Z = 35) divided by 97.
    private static int Mod97(string code)
    {
        var remainder = 0;
        foreach (var c in code)
        {
            var value = char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10;
            remainder = value >= 10
                ? (remainder * 100 + value) % 97
                : (remainder * 10 + value) % 97;
        }
        return remainder;
    }
}
