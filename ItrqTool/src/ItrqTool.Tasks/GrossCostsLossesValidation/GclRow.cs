using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

/// <summary>What a <see cref="GclRow"/> is on the sheet.</summary>
public enum GclRowKind
{
    /// <summary>A header-block field (reference year, year type, reference period): one value cell.</summary>
    Field,
    /// <summary>The totals row: total gross costs and total recoveries.</summary>
    Totals,
    /// <summary>One row of the incident table (used or not).</summary>
    Incident,
}

/// <summary>
/// One cell as read from a workbook. <see cref="Text"/> is the cell text (null when blank);
/// <see cref="Value"/> is the text unless the cell holds a placeholder (see <see cref="IsPlaceholder"/>),
/// so every presence and conformance check sees a placeholder as missing.
/// </summary>
public sealed record GclCell
{
    public required string Column { get; init; }
    public required int Row { get; init; }
    /// <summary>The cell text; null when blank or whitespace.</summary>
    public string? Text { get; init; }
    /// <summary>The locale-safe CLR value (a double for a number, a DateTime for a date).</summary>
    public object? NativeValue { get; init; }

    public string? DvType { get; init; }
    public string? DvOperator { get; init; }
    public string? DvFormula { get; init; }
    public string? DvFormula2 { get; init; }
    /// <summary>The List DV's allowed values (inline parsed, range-ref / named list resolved); null otherwise.</summary>
    public IReadOnlyList<string>? DvListValues { get; init; }

    /// <summary>
    /// Placeholder rule (user decision 2026-12-18): content whose trimmed text starts with <c>&lt;</c>
    /// or ends with <c>&gt;</c> is a placeholder (the template ships e.g. <c>&lt; Reference year &gt;</c>)
    /// and counts as missing.
    /// </summary>
    public bool IsPlaceholder => Text is not null && IsPlaceholderText(Text);

    /// <summary>The value a response provides: the text, or null when blank or a placeholder.</summary>
    public string? Value => IsPlaceholder ? null : Text;

    public string Address => $"{Column}{Row}";

    public static bool IsPlaceholderText(string text)
    {
        var t = text.Trim();
        return t.StartsWith('<') || t.EndsWith('>');
    }
}

/// <summary>
/// One checked row of the "Gross costs and losses" sheet, as read from a workbook with its structure
/// file. Rows align by <see cref="XrefId"/> (current ↔ template); there is no cross-year side.
/// <see cref="Cells"/> holds the row's read cells by column letter (upper case).
/// </summary>
/// <remarks>
/// <see cref="QuestionText"/> is the field label (fields), the totals label (totals) or the table header
/// of the column a check looks at (incidents: <see cref="GclScoped"/> sets it per check).
/// <see cref="QuestionNumber"/> is the incident number (column B) for incident rows.
/// </remarks>
public sealed record GclRow : IAlignmentIdentity
{
    public required GclRowKind Kind { get; init; }
    /// <summary>Field role (referenceYear, yearType, referencePeriod), "totals", or "incident".</summary>
    public required string Role { get; init; }
    public required int RowNumber { get; init; }
    public required string Key { get; init; }
    public required string Text { get; init; }
    /// <summary>The incident number cell (column B) as text; null for other kinds or a blank cell.</summary>
    public string? Number { get; init; }
    /// <summary>Incident rows: any of the data cells (date, reference, gross costs, recoveries) has content.</summary>
    public bool IsUsed { get; init; }
    public required IReadOnlyDictionary<string, GclCell> Cells { get; init; }

    public GclCell? Cell(string column) => Cells.GetValueOrDefault(column);

    // ── IAlignmentIdentity ──
    public string? XrefId => Key;
    public string OriginalText => Text;
    public string QuestionText => Text;
    public string SectionName => "";
    public string? QuestionNumber => Kind == GclRowKind.Incident ? Number?.Trim() : null;
}
