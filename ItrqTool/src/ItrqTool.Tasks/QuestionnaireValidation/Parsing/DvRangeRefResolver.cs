using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.QuestionnaireValidation.Parsing;

/// <summary>
/// Resolves range-ref List DV sources (e.g. <c>Lists!$A$1:$A$2</c>) to their backing-cell
/// text values and stamps them onto the question record, mirroring <see cref="DvPatcher"/>'s
/// shape. Complements the inline-List path wired in the profile's <c>ApplyDv</c> lambda
/// (5a-iii) — that path yields <c>null</c> for range-ref sources, which this pass then fills.
/// </summary>
/// <remarks>
/// Designed for a post-<see cref="DvPatcher"/> pass inside a per-workbook read/parse/patch
/// method. At call time the question records already carry their patched DV fields
/// (<c>DvType</c>, <c>DvFormula</c>, …); this class reads the DV formula off the record
/// directly and dispatches on source kind:
/// <list type="bullet">
///   <item><b>RangeRef</b> — calls <see cref="IExcelStructureReader.ReadCells"/> on the
///     backing A1 range, once per distinct source. A source that cannot be read leaves the list unresolved.</item>
///   <item><b>NamedRange</b> — calls
///     <see cref="IExcelStructureReader.ResolveDefinedNameValues"/> with the bare name
///     (leading <c>=</c> stripped); returns <c>null</c> if absent or all-blank →
///     unresolved.</item>
///   <item><b>Inline</b> — already resolved in the profile's <c>ApplyDv</c> lambda
///     (5a-iii); the <c>currentListValuesSelector</c> non-null guard skips it here.</item>
/// </list>
/// </remarks>
public static class DvRangeRefResolver
{
    /// <summary>
    /// For each question whose List DV source is a <see cref="DvListSourceKind.RangeRef"/>,
    /// reads the backing cells and stamps the resolved values via <paramref name="stampListValues"/>.
    /// Questions where the inline path already resolved the list (non-null
    /// <paramref name="currentListValuesSelector"/> result) are left unchanged.
    /// Questions with an empty backing range (all blank cells) are also left unchanged so the
    /// conformance evaluator treats them as unresolvable rather than always-conformant.
    /// </summary>
    public static IReadOnlyList<T> Resolve<T>(
        IExcelStructureReader reader,
        string filePath,
        string dvCellSheetName,
        IReadOnlyList<T> questions,
        Func<T, string?> dvTypeSelector,
        Func<T, string?> dvFormulaSelector,
        Func<T, IReadOnlyList<string>?> currentListValuesSelector,
        Func<T, IReadOnlyList<string>, T> stampListValues)
        where T : class
    {
        if (questions.Count == 0) return questions;

        // One read per distinct source: a dropdown filled down a table names the same list on every row,
        // and each read opens the workbook.
        var bySource = new Dictionary<string, IReadOnlyList<string>?>(StringComparer.Ordinal);
        IReadOnlyList<string>? ValuesOf(string formula)
        {
            var source = formula.Trim();
            if (!bySource.TryGetValue(source, out var values))
                bySource[source] = values = TryReadList(reader, filePath, dvCellSheetName, source);
            return values;
        }

        return questions
            .Select(q =>
            {
                var dvType    = dvTypeSelector(q);
                var dvFormula = dvFormulaSelector(q);

                // Gate: List DV, not already resolved by the inline path.
                if (!string.Equals(dvType, "List", StringComparison.OrdinalIgnoreCase))
                    return q;
                if (currentListValuesSelector(q) is not null)
                    return q;
                if (string.IsNullOrEmpty(dvFormula))
                    return q;
                return ValuesOf(dvFormula) is { } values ? stampListValues(q, values) : q;
            })
            .ToList();
    }

    // The values of one list source; null when it has none or cannot be read. A source that cannot be read
    // (deleted sheet, #REF!, another workbook, a formula such as INDIRECT, a broken name) is the workbook's
    // problem, not the task's (user decision 2026-12-28): the list stays unresolved, and a check that needs
    // it reports the unresolvable vocabulary. A workbook that cannot be opened still fails the task.
    private static IReadOnlyList<string>? TryReadList(
        IExcelStructureReader reader, string filePath, string dvCellSheetName, string source)
    {
        try
        {
            switch (DvListParser.ClassifySource(source))
            {
                case DvListSourceKind.RangeRef:
                    var (sheet, a1Range) = ParseRangeRefFormula(source, dvCellSheetName);
                    var values = reader.ReadCells(filePath, sheet, [a1Range]).Values
                        .Select(c => c.TextValue)
                        .Where(t => !string.IsNullOrWhiteSpace(t))
                        .Select(t => t!.Trim())
                        .ToList();
                    return values.Count == 0 ? null : values;   // all blank → unresolved, never "no value allowed"

                case DvListSourceKind.NamedRange:
                    var name = source.StartsWith('=') ? source[1..].Trim() : source;
                    var named = reader.ResolveDefinedNameValues(filePath, dvCellSheetName, name);
                    return named is { Count: > 0 } ? named : null;

                default:
                    return null;
            }
        }
        catch (Exception ex) when (!IsFileAccessOrCancellation(ex))
        {
            return null;
        }
    }

    // The reader wraps a failure to open the workbook (locked, deleted), so the causes are looked at too.
    internal static bool IsFileAccessOrCancellation(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
                return true;
        return false;
    }

    // Parses a (=-stripped, trimmed) DV range-ref formula into (sheetName, a1Range).
    // Handles: "Lists!$A$1:$A$2", "Sheet1!A1:A3", "'My Sheet'!$A$1:$A$2", "'O''Brien'!$A$1:$A$2",
    // "A1:A3" (same-sheet). $-stripping on both sheetPart and rangePart is always applied.
    public static (string Sheet, string Range) ParseRangeRefFormula(
        string dvFormula, string fallbackSheet)
    {
        var s = dvFormula.Trim();
        if (s.StartsWith('=')) s = s[1..].Trim();

        if (s.Contains('!'))
        {
            var bangIdx = s.LastIndexOf('!');
            var sheetPart = s[..bangIdx];
            var rangePart = s[(bangIdx + 1)..];

            // Unquote: strip surrounding single-quotes (e.g. 'My Sheet' → My Sheet),
            // then collapse escaped '' → ' (e.g. 'O''Brien' → O'Brien).
            if (sheetPart.StartsWith('\'') && sheetPart.EndsWith('\'') && sheetPart.Length >= 2)
                sheetPart = sheetPart[1..^1];
            sheetPart = sheetPart.Replace("''", "'");

            sheetPart = sheetPart.Replace("$", "");
            rangePart = rangePart.Replace("$", "");

            return (sheetPart, rangePart);
        }

        // Bare A1 range with no sheet qualifier — same sheet as the DV cell.
        return (fallbackSheet, s.Replace("$", ""));
    }
}
