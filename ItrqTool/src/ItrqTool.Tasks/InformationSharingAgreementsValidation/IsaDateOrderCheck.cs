using System.Globalization;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

// ── IsaDateOrderCheck — a membership ends before it was validated ──
//
// sanity.cessation-date.before-validation-date (SanityCheck, Error; user decision 2026-12-18): in a
// row the check sees, the date of cessation is earlier than the date of validation of membership (days only; a
// time of day is ignored). The
// finding is at the cessation cell and quotes both dates. Both cells must hold a NATIVE date (a date
// cell, or a date serial stored as a number — what the Date DV conformance accepts); otherwise the
// check is skipped: a missing or text date is reported by the required / conformance checks.
public sealed class IsaDateOrderCheck : IExtensionCheck<IsaRow>
{
    public const string BeforeId = "sanity.cessation-date.before-validation-date";

    private readonly string _validationColumn;
    private readonly string _cessationColumn;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public IsaDateOrderCheck(string validationColumn, string cessationColumn)
    {
        if (string.IsNullOrWhiteSpace(validationColumn))
            throw new ArgumentException("validationColumn must be non-empty.", nameof(validationColumn));
        if (string.IsNullOrWhiteSpace(cessationColumn))
            throw new ArgumentException("cessationColumn must be non-empty.", nameof(cessationColumn));
        _validationColumn = validationColumn;
        _cessationColumn = cessationColumn;
        _descriptors =
        [
            new FindingDescriptor(BeforeId, FindingEvaluation.Error, ValidationCheck.SanityCheck,
                "The date of cessation of membership is earlier than the date of validation of membership."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<IsaRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var cur in alignment.Aligned.Select(a => a.Current))
        {
            if (!TryDate(cur.Cell(_validationColumn), out var validated) ||
                !TryDate(cur.Cell(_cessationColumn), out var ceased) ||
                ceased.Date >= validated.Date)   // the same day is not earlier, whatever the time
                continue;

            var address = $"{_cessationColumn}{cur.RowNumber}";
            findings.Add(emitter.Emit(BeforeId,
                address, cur.QuestionNumber, cur.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"The date of cessation at {address} ({Show(ceased)}) is earlier than the date of validation " +
                $"at {_validationColumn}{cur.RowNumber} ({Show(validated)})."));
        }
        return findings;
    }

    /// <summary>A native date of a cell that provides a value: a DateTime, or a finite date serial.</summary>
    internal static bool TryDate(IsaCell? cell, out DateTime date)
    {
        date = default;
        if (cell?.Value is null)
            return false;
        switch (cell.NativeValue)
        {
            case DateTime dt:
                date = dt;
                return true;
            case double d when double.IsFinite(d) && d is > -657435.0 and < 2958466.0:
                date = DateTime.FromOADate(d);
                return true;
            default:
                return false;
        }
    }

    private static readonly string[] TextDates =
    [
        "d.M.yyyy", "d.M.yy", "d. M. yyyy", "yyyy-M-d", "yyyy/M/d", "d/M/yyyy", "M/d/yyyy", "d/M/yy", "d-M-yyyy", "d-M-yy",
        "d MMM yyyy", "d MMMM yyyy", "d. MMM yyyy", "d. MMMM yyyy", "d-MMM-yyyy", "d-MMM-yy",
        "MMM d, yyyy", "MMMM d, yyyy", "MMM d yyyy", "MMMM d yyyy",
    ];

    // Each also with a time, as exports write it.
    private static readonly string[] TextDateFormats =
        [.. TextDates, .. TextDates.Select(f => f + " H:mm"), .. TextDates.Select(f => f + " H:mm:ss")];

    // English and German month names; de-AT for "Jänner".
    private static readonly CultureInfo[] TextDateCultures =
        [CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("de-DE"), CultureInfo.GetCultureInfo("de-AT")];

    /// <summary>
    /// True when the cell holds a date: a native one (<see cref="TryDate"/>) or a date entered as text
    /// (user decision 2026-12-28). "ongoing", "n/a" and the like are no dates. Only whether it is a date matters
    /// here, so the reading of 1/2/2025 as day/month or month/day does not.
    /// </summary>
    internal static bool HoldsDate(IsaCell? cell) =>
        TryDate(cell, out _)
        || (cell?.Value is { } text && TextDateCultures.Any(culture =>
            DateTime.TryParseExact(text.Trim(), TextDateFormats, culture, DateTimeStyles.None, out _)));

    private static string Show(DateTime d) =>
        d.TimeOfDay == TimeSpan.Zero
            ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
