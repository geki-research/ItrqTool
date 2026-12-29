using ItrqTool.Domain;

namespace ItrqTool.Tasks.Shared;

/// <summary>One cell of a question that is compared between the two years, next to the question text itself.</summary>
/// <param name="Role">What the column holds. The two years are paired by it, so a column may move.</param>
/// <param name="RowOffset">0 = the question's first row.</param>
/// <param name="Column">Column letter in this year's workbook.</param>
/// <param name="Row">Sheet row in this year's workbook.</param>
public sealed record DiffCell(string Role, int RowOffset, string Column, int Row, string Text, CellRules Rules)
{
    /// <summary>Last sheet row of the cell; differs from <see cref="Row"/> for a merged one.</summary>
    public int LastRow { get; init; } = Row;

    /// <summary>True when the text is compared elsewhere (question text, number), so the cell stands for its rules only.</summary>
    public bool RulesOnly { get; init; }

    public string Address => $"{Column}{Row}";
}

/// <summary>A cell that differs between the years; <c>Old</c> or <c>New</c> is null when only one year has it.</summary>
public sealed record DiffCellChange(
    DiffCell? Old, DiffCell? New, bool TextChanged, bool DvChanged, bool CfChanged)
{
    public string Role => (Old ?? New)!.Role;
}

public static class DiffCells
{
    public const string Answer = "Answer";
    public const string Explanation = "Requested explanation";
    public const string Number = "Number";
    public const string QuestionText = "Question text";

    /// <summary>Names an additional column cannot have, because the diffs use them for their own columns.</summary>
    public static readonly IReadOnlyList<string> OwnRoles = [Answer, Explanation, Number, QuestionText];

    /// <summary>The cell to compare, or null when it holds neither text nor a rule or is covered by a merged cell.</summary>
    public static DiffCell? From(
        string role, int rowOffset, string column, ExcelRowStructure row,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? lists = null)
    {
        if (!row.CellsByColumn.TryGetValue(column, out var cell) || cell.IsCoveredByMerge)
            return null;
        var rules = CellRules.Of(cell, lists);
        var text = cell.TextValue ?? "";
        return string.IsNullOrWhiteSpace(text) && !rules.HasAny
            ? null
            : new DiffCell(role, rowOffset, column, row.RowNumber, text, rules)
                { LastRow = row.RowNumber + cell.MergedRowCount - 1 };
    }

    /// <summary>The rules of a cell whose text is compared elsewhere. Every question has it, with or without a rule.</summary>
    public static DiffCell RulesOf(
        string role, int rowOffset, string column, ExcelRowStructure row,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? lists = null)
        => new(role, rowOffset, column, row.RowNumber, "",
            row.CellsByColumn.TryGetValue(column, out var cell) ? CellRules.Of(cell, lists) : CellRules.None)
            { RulesOnly = true };

    /// <summary>Compares the cells of a matched question; the result keeps the order of the cells.</summary>
    public static IReadOnlyList<DiffCellChange> Compare(
        IReadOnlyList<DiffCell> previous, IReadOnlyList<DiffCell> current)
    {
        static (string, int) Key(DiffCell c) => (c.Role.ToUpperInvariant(), c.RowOffset);
        var previousByKey = previous.ToDictionary(Key);
        var currentByKey = current.ToDictionary(Key);

        var changes = new List<DiffCellChange>();
        foreach (var key in previous.Concat(current).OrderBy(c => c.RowOffset).Select(Key).Distinct())
        {
            var old = previousByKey.GetValueOrDefault(key);
            var @new = currentByKey.GetValueOrDefault(key);
            var textChanged = !DiffText.Same(old?.Text, @new?.Text);
            var dvChanged = CellRules.DvDiffers(old?.Rules, @new?.Rules);
            var cfChanged = CellRules.CfDiffers(old?.Rules, @new?.Rules);
            if (textChanged || dvChanged || cfChanged)
                changes.Add(new DiffCellChange(old, @new, textChanged, dvChanged, cfChanged));
        }
        return changes;
    }
}
