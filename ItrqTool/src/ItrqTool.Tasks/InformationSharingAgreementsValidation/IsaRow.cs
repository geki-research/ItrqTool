using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

/// <summary>
/// One cell as read from a workbook. <see cref="Text"/> is the cell text (null when blank);
/// <see cref="Value"/> is the text unless the cell holds a placeholder (see <see cref="IsPlaceholder"/>),
/// so every presence and conformance check sees a placeholder as missing.
/// </summary>
public sealed record IsaCell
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
    /// Placeholder rule (as GCL, user decision 2026-12-18): content whose trimmed text starts with
    /// <c>&lt;</c> or ends with <c>&gt;</c> is a placeholder and counts as missing. The 2025 ISA template
    /// ships none; the rule is kept so a placeholder a later template adds is not taken for a value.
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
/// One row of the "Information sharing agreements" table (used or not), as read from a workbook with
/// its structure file. Rows align by <see cref="XrefId"/> (current ↔ template); the previous response is
/// compared by agreement name after the pipeline (<see cref="IsaAgreementNotListedCheck"/>).
/// <see cref="Cells"/> holds the row's read cells by column letter (upper case).
/// </summary>
/// <remarks>
/// <see cref="QuestionText"/> is the table header of the column a check looks at
/// (<see cref="IsaScoped"/> sets it per check). There is no number column, so
/// <see cref="QuestionNumber"/> is null.
/// </remarks>
public sealed record IsaRow : IAlignmentIdentity
{
    public required int RowNumber { get; init; }
    public required string Key { get; init; }
    public required string Text { get; init; }
    /// <summary>Any of the table's cells (name, validation date, cessation date, scope) has content.</summary>
    public bool IsUsed { get; init; }
    public required IReadOnlyDictionary<string, IsaCell> Cells { get; init; }

    public IsaCell? Cell(string column) => Cells.GetValueOrDefault(column);

    // ── IAlignmentIdentity ──
    public string? XrefId => Key;
    public string OriginalText => Text;
    public string QuestionText => Text;
    public string SectionName => "";
    public string? QuestionNumber => null;
}
