using ItrqTool.Domain;

namespace ItrqTool.Tasks.Shared;

public static class CfDisplayFormatter
{
    private static readonly Dictionary<string, string> CfOperatorWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Equal"]             = "equal to",
        ["NotEqual"]          = "not equal to",
        ["GreaterThan"]       = "greater than",
        ["LessThan"]          = "less than",
        ["EqualOrGreaterThan"] = "greater than or equal to",
        ["EqualOrLessThan"]   = "less than or equal to",
        ["Between"]           = "between",
        ["NotBetween"]        = "not between",
    };

    // Types whose condition is a text (shown quoted) or needs no value at all.
    private static readonly Dictionary<string, string> TextTypeWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ContainsText"]    = "text contains",
        ["NotContainsText"] = "text does not contain",
        ["StartsWith"]      = "text starts with",
        ["EndsWith"]        = "text ends with",
    };

    private static readonly Dictionary<string, string> PlainTypeWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["IsBlank"]     = "blank",
        ["NotBlank"]    = "not blank",
        ["IsError"]     = "error",
        ["NotError"]    = "no error",
        ["IsDuplicate"] = "duplicate value",
        ["IsUnique"]    = "unique value",
    };

    /// <summary>All conditional formats of a cell, in priority order; "—" when it has none.</summary>
    public static string FormatAll(IReadOnlyList<ExcelConditionalFormat> formats)
        => formats.Count == 0
            ? "—"
            : string.Join("; ", formats.Select(f => f.Details ?? Format(f.Type, f.Operator, f.Value, f.Value2)));

    public static string Format(string? cfType, string? cfOperator, string? cfValue, string? cfValue2)
    {
        if (cfType is null) return "—";

        if (string.Equals(cfType, "CellIs", StringComparison.OrdinalIgnoreCase))
        {
            var opWords = cfOperator is not null && CfOperatorWords.TryGetValue(cfOperator, out var ow)
                          ? ow : (cfOperator ?? string.Empty);

            bool rangeable = string.Equals(cfOperator, "Between", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(cfOperator, "NotBetween", StringComparison.OrdinalIgnoreCase);

            var valuePart = rangeable
                ? $"{cfValue} and {cfValue2}"
                : cfValue ?? string.Empty;

            return $"{opWords} {valuePart}";
        }

        if (string.Equals(cfType, "Expression", StringComparison.OrdinalIgnoreCase))
            return "Formula: " + cfValue;

        if (TextTypeWords.TryGetValue(cfType, out var textWords))
            return $"{textWords} \"{cfValue}\"";

        if (PlainTypeWords.TryGetValue(cfType, out var plainWords))
            return plainWords;

        // Any other type (colour scale, icon set, ...): its name, with the values it was compared by.
        var values = new[] { cfValue, cfValue2 }.Where(v => !string.IsNullOrEmpty(v)).ToList();
        return values.Count == 0 ? cfType : $"{cfType} ({string.Join(", ", values)})";
    }
}
