using ItrqTool.Domain;

namespace ItrqTool.Tasks.Shared;

public static class CfComparer
{
    public static bool IsCfChanged(
        string? oldType, string? oldOp, string? oldValue, string? oldValue2,
        string? newType, string? newOp, string? newValue, string? newValue2)
    {
        return !string.Equals(oldType,   newType,   StringComparison.Ordinal)
            || !string.Equals(oldOp,     newOp,     StringComparison.Ordinal)
            || !string.Equals(oldValue,  newValue,  StringComparison.Ordinal)
            || !string.Equals(oldValue2, newValue2, StringComparison.Ordinal);
    }

    /// <summary>
    /// Compares all conditional formats of a cell, in priority order: one more, one less, another order or
    /// a changed member each count as a change.
    /// </summary>
    public static bool IsCfChanged(
        IReadOnlyList<ExcelConditionalFormat> oldFormats, IReadOnlyList<ExcelConditionalFormat> newFormats)
        => oldFormats.Count != newFormats.Count || !oldFormats.Zip(newFormats).All(f => Same(f.First, f.Second));

    private static bool Same(ExcelConditionalFormat a, ExcelConditionalFormat b)
        => a.Type == b.Type && a.Operator == b.Operator && a.Details == b.Details
           && (a.RelativeValues is not null && b.RelativeValues is not null
               ? a.RelativeValues == b.RelativeValues
               : a.Value == b.Value && a.Value2 == b.Value2);
}
