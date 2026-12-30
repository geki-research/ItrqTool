namespace ItrqTool.Tasks.Shared;

public static class DvComparer
{
    public static bool IsDvChangedFull(
        string? oldType, string? oldOp, string? oldFormula, string? oldFormula2,
        string? newType, string? newOp, string? newFormula, string? newFormula2)
    {
        if (!string.Equals(oldType, newType, StringComparison.Ordinal))
            return true;

        if (oldType is null) return false;

        if (IsDvList(oldType))
            return !ListValuesEqual(oldFormula, newFormula);

        if (!string.Equals(oldOp, newOp, StringComparison.Ordinal))
            return true;

        if (!string.Equals(oldFormula, newFormula, StringComparison.Ordinal))
            return true;

        if (!string.Equals(oldFormula2, newFormula2, StringComparison.Ordinal))
            return true;

        return false;
    }

    /// <summary>
    /// Like the overload without items, and additionally compares the items behind a dropdown reference
    /// (the reference can stay the same while the auditor changes the list it points at). Items that are
    /// null could not be read; then only the reference is compared.
    /// </summary>
    public static bool IsDvChangedFull(
        string? oldType, string? oldOp, string? oldFormula, string? oldFormula2, IReadOnlyList<string>? oldItems,
        string? newType, string? newOp, string? newFormula, string? newFormula2, IReadOnlyList<string>? newItems)
    {
        if (!IsDvList(oldType) || !IsDvList(newType))
            return IsDvChangedFull(oldType, oldOp, oldFormula, oldFormula2, newType, newOp, newFormula, newFormula2);

        var (oldInline, newInline) = (InlineItems(oldFormula), InlineItems(newFormula));
        if (oldInline is not null && newInline is not null)
            return !SameItems(oldInline, newInline);
        return oldInline is not null || newInline is not null
            || !string.Equals(oldFormula, newFormula, StringComparison.OrdinalIgnoreCase)
            || (oldItems is not null && newItems is not null && !SameItems(oldItems, newItems));
    }

    private static IReadOnlyList<string>? InlineItems(string? formula)
        => formula is not null && DropdownSource.KindOf(formula) == DropdownSourceKind.Inline
            ? DvListParser.ParseInline(formula) : null;

    private static bool SameItems(IReadOnlyList<string> a, IReadOnlyList<string> b)
        => a.Order(StringComparer.Ordinal).SequenceEqual(b.Order(StringComparer.Ordinal));

    private static bool IsDvList(string? dvType)
        => string.Equals(dvType, "List", StringComparison.OrdinalIgnoreCase);

    private static bool ListValuesEqual(string? oldFormula, string? newFormula)
    {
        if (oldFormula is null && newFormula is null) return true;
        if (oldFormula is null || newFormula is null) return false;

        bool oldInline = IsInlineList(oldFormula);
        bool newInline = IsInlineList(newFormula);

        if (oldInline && newInline)
        {
            var oldItems = ParseInlineList(oldFormula);
            var newItems = ParseInlineList(newFormula);
            return oldItems.SequenceEqual(newItems);
        }

        return string.Equals(oldFormula, newFormula, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInlineList(string formula)
        => !formula.StartsWith("=")
        && (!formula.Contains('$') || DvListParser.ClassifySource(formula) == DvListSourceKind.Inline);   // "US$,EUR"

    private static IReadOnlyList<string> ParseInlineList(string formula)
    {
        var s = formula.Trim().Trim('"');
        return s.Split(',')
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
    }
}
