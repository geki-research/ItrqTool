using System.Text.RegularExpressions;
using ItrqTool.Domain;

namespace ItrqTool.Tasks.QuestionnaireStructure;

/// <summary>A declared chapter or section header row and the name expected there.</summary>
public sealed record StructureNameExpectation(int Row, string Kind, string ExpectedName);

/// <summary>A declared header row whose name in the worksheet differs from the expected one.</summary>
public sealed record StructureNameMismatch(int Row, string Cell, string Kind, string ExpectedName, string? ActualName);

/// <summary>
/// Compares the chapter and section names in a worksheet with the names a structure file expects. A
/// different name means the declared rows no longer fit the sheet. Whitespace runs are collapsed and the
/// ends trimmed before an Ordinal comparison, so a trailing space in the sheet does not count.
/// </summary>
public static class StructureNameCheck
{
    private static readonly Regex WhitespaceRuns = new(@"\s+", RegexOptions.Compiled);

    public static IReadOnlyList<StructureNameMismatch> Verify(
        IReadOnlyList<ExcelRowStructure> rows, string nameColumn, IEnumerable<StructureNameExpectation> expected)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(expected);

        var column = nameColumn.ToUpperInvariant();
        var byRow = rows.ToDictionary(r => r.RowNumber);
        var mismatches = new List<StructureNameMismatch>();
        foreach (var e in expected)
        {
            string? actual = null;
            if (byRow.TryGetValue(e.Row, out var row) && row.CellsByColumn.TryGetValue(column, out var cell))
                actual = cell.TextValue;
            if (!string.Equals(Normalize(actual), Normalize(e.ExpectedName), StringComparison.Ordinal))
                mismatches.Add(new StructureNameMismatch(e.Row, $"{column}{e.Row}", e.Kind, e.ExpectedName,
                    string.IsNullOrWhiteSpace(actual) ? null : actual));
        }
        return mismatches;
    }

    private static string Normalize(string? s) => WhitespaceRuns.Replace(s ?? "", " ").Trim();
}
