using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;

namespace ItrqTool.Tasks.Shared;

/// <summary>
/// The workbook reader of a validation task. It remembers the cells with two data-validation rules that the task's sheet
/// readers <see cref="Note(IExcelStructureReader,string,string,IEnumerable{KeyValuePair{string,ExcelCellStructure}})"/>,
/// i.e. those inside the configured sections, and adds a warning about them to the task's messages. No workbook is opened
/// more often for it.
/// </summary>
/// <remarks>One instance per task; a task runs once at a time.</remarks>
public sealed class OverlappingRuleCollector(IExcelStructureReader inner) : IExcelStructureReader
{
    private readonly Dictionary<(string Path, string Sheet), Dictionary<string, ExcelCellStructure>> _noted = [];

    /// <summary>Does nothing when <paramref name="reader"/> is another reader, e.g. in a unit test of a sheet reader.</summary>
    public static void Note(IExcelStructureReader reader, string path, string sheetName,
        IEnumerable<KeyValuePair<string, ExcelCellStructure>> cells)
    {
        if (reader is not OverlappingRuleCollector collector) return;
        foreach (var (address, cell) in cells)
        {
            if (cell?.IgnoredDataValidation is null) continue;
            if (!collector._noted.TryGetValue((path, sheetName), out var noted))
                collector._noted[(path, sheetName)] = noted = new(StringComparer.OrdinalIgnoreCase);
            noted[address] = cell;
        }
    }

    /// <summary>Reads the rows of a questionnaire and notes every cell inside the sections, whatever its column.</summary>
    public IReadOnlyList<ExcelRowStructure> ReadRows(string filePath, string sheetName, QuestionnaireLayout layout)
    {
        var rows = inner.ReadRows(filePath, sheetName);
        foreach (var row in rows)
            if (row.OverlappingRuleCells is { } cells
                && layout.Sections.Any(s => row.RowNumber >= s.FirstQuestionRow && row.RowNumber <= s.LastQuestionRow))
                Note(this, filePath, sheetName, cells);
        return rows;
    }

    /// <summary>Runs the task and adds the warnings to its messages.</summary>
    public async Task<TaskResult> RunAsync(
        TaskExecutionContext context, CancellationToken ct, Func<TaskExecutionContext, CancellationToken, Task<TaskResult>> body)
    {
        _noted.Clear();
        var result = await body(context, ct);
        var warnings = _noted
            .SelectMany(n => OverlappingRuleMessages.FromCells(n.Key.Sheet, n.Value)
                .Select(r => OverlappingRuleMessages.Warning(
                    OverlappingRuleMessages.Describe(Path.GetFileName(n.Key.Path), r))))
            .ToList();
        return warnings.Count == 0 ? result : result with { Messages = [.. warnings, .. result.Messages] };
    }

    public IReadOnlyList<ExcelRowStructure> ReadRows(string filePath, string sheetName) => inner.ReadRows(filePath, sheetName);

    public IReadOnlyDictionary<string, ExcelCellStructure> ReadCells(string filePath, string sheetName, IReadOnlyList<string> a1Ranges)
        => inner.ReadCells(filePath, sheetName, a1Ranges);

    public IReadOnlyList<string>? ResolveDefinedNameValues(string filePath, string sheetName, string name)
        => inner.ResolveDefinedNameValues(filePath, sheetName, name);

    public IReadOnlyList<string>? ReadDefinedNameTexts(string filePath, string sheetName, string name)
        => inner.ReadDefinedNameTexts(filePath, sheetName, name);

    public IReadOnlyList<ExcelRuleArea> GetRuleAreas(string filePath, string sheetName) => inner.GetRuleAreas(filePath, sheetName);

    public IReadOnlyDictionary<string, ExcelCellStructure> ReadOverlappingRuleCells(
        string filePath, string sheetName, IReadOnlyList<(int First, int Last)> rows)
        => inner.ReadOverlappingRuleCells(filePath, sheetName, rows);

    public IReadOnlyList<string> GetWorksheetNames(string filePath) => inner.GetWorksheetNames(filePath);
}
