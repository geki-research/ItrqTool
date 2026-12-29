using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using ItrqTool.Domain;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// Lets a test change the workbooks of a fixture right before the task runs, and see the task's messages; the fixtures
/// themselves only return the report. Set <see cref="Current"/> before calling the fixture.
/// </summary>
internal sealed class TaskProbe
{
    private static readonly AsyncLocal<TaskProbe?> Active = new();

    public static TaskProbe Start(Action<IReadOnlyDictionary<string, string>> beforeRun) => Active.Value = new TaskProbe(beforeRun);

    private readonly Action<IReadOnlyDictionary<string, string>> _beforeRun;

    private TaskProbe(Action<IReadOnlyDictionary<string, string>> beforeRun) => _beforeRun = beforeRun;

    public IReadOnlyList<TaskMessage> Messages { get; private set; } = [];

    public IEnumerable<string> Warnings => Messages.Where(m => m.Severity == MessageSeverity.Warning).Select(m => m.Text);

    public static async Task<TaskResult> Run(IWorkflowTask task, TaskExecutionContext context)
    {
        var probe = Active.Value;
        probe?._beforeRun(context.InputPaths);
        var result = await task.ExecuteAsync(context, CancellationToken.None);
        if (probe is not null) probe.Messages = result.Messages;
        return result;
    }

    /// <summary>
    /// Adds a dropdown rule after the rules the sheet has. ClosedXML cannot create a second rule for a cell, and drops one
    /// when it saves, so this must be the last change to the file.
    /// </summary>
    public static void AddRule(string path, string sheetName, string range, string items)
    {
        using var doc = SpreadsheetDocument.Open(path, isEditable: true);
        var book = doc.WorkbookPart!;
        var id = book.Workbook.Descendants<Sheet>().Single(s => s.Name == sheetName).Id!;
        var ws = ((WorksheetPart)book.GetPartById(id!)).Worksheet;
        var rules = ws.Elements<DataValidations>().SingleOrDefault();
        if (rules is null)
            ws.InsertAfter(rules = new DataValidations(),
                (OpenXmlElement?)ws.Elements<ConditionalFormatting>().LastOrDefault()
                ?? (OpenXmlElement?)ws.Elements<MergeCells>().SingleOrDefault() ?? ws.Elements<SheetData>().Single());
        rules.Append(new DataValidation
        {
            Type = DataValidationValues.List, AllowBlank = true, ShowErrorMessage = true,
            SequenceOfReferences = new ListValue<StringValue>([new StringValue(range)]),
            Formula1 = new Formula1($"\"{items}\""),
        });
        rules.Count = (uint)rules.Elements<DataValidation>().Count();
        ws.Save();
    }

    public static string FirstSheet(string path)
    {
        using var doc = SpreadsheetDocument.Open(path, isEditable: false);
        return doc.WorkbookPart!.Workbook.Descendants<Sheet>().First().Name!;
    }
}
