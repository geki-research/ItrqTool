using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.ClqV01;
using ItrqTool.Integration.Tests.ClqV02;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Integration.Tests.ValidationTasks;
using ItrqTool.Tasks;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.ClqV0xCrossVersion;

/// <summary>
/// A consistent CLQ trio whose previous year has the other version: the current response and template of
/// <paramref name="version"/> and a previous response of <see cref="Previous"/>, all from the baseline factories
/// (the same 193 questions with the same rows and XrefIds in both versions) and the production structure files.
/// Unedited, the trio has no findings.
/// </summary>
public sealed class ClqCrossVersionFixture(string version, string dir)
{
    public string Version  { get; } = version;
    public string Previous { get; } = Other(version);
    public string CurrentPath  => Path.Combine(dir, "clq_current_response.xlsx");
    public string TemplatePath => Path.Combine(dir, "clq_empty_template.xlsx");
    public string PreviousPath => Path.Combine(dir, "clq_previous_response.xlsx");

    /// <summary>The XrefId column of the current and of the previous year.</summary>
    public string Xref         => XrefColumn(Version);
    public string PreviousXref => XrefColumn(Previous);

    public static string Other(string version) => version == "v01" ? "v02" : "v01";
    private static string XrefColumn(string version) => version == "v01" ? "N" : "O";

    internal static ClqStructure Structure(string version) =>
        ClqStructureLoader.Load(File.ReadAllText(ClqTaskParameters.StructurePath(version)), version);

    /// <summary>The rows of all 193 questions (the same in both versions).</summary>
    public IReadOnlyList<int> QuestionRows() =>
        Structure(Version).Sections!
            .SelectMany(s => Enumerable.Range(s!.FirstDataRow!.Value, s.LastDataRow!.Value - s.FirstDataRow.Value + 1))
            .ToList();

    public ClqCrossVersionFixture Write()
    {
        WriteYear(Version, CurrentPath, TemplatePath, previous: null);
        WriteYear(Previous, current: null, template: null, PreviousPath);
        return this;
    }

    /// <summary>Writes the previous response in the CURRENT version's layout, i.e. the wrong workbook.</summary>
    public void WritePreviousInTheCurrentVersion() => WriteYear(Version, null, null, PreviousPath);

    private static void WriteYear(string version, string? current, string? template, string? previous)
    {
        var errors = ClqValidationTaskSettings.TryParse(ClqTaskParameters.For(version), withStability: version == "v02", out var settings);
        errors.Should().BeEmpty();
        if (version == "v01")
        {
            var config = Structure(version).ToV01Config(settings!);
            var trio = ClqV01BaselineFactory.Build(config);
            if (current  is not null) ClqV01WorkbookWriter.Write(current,  config.SheetName, trio.Current);
            if (template is not null) ClqV01WorkbookWriter.Write(template, config.SheetName, trio.Template);
            if (previous is not null) ClqV01WorkbookWriter.Write(previous, config.SheetName, trio.Previous);
        }
        else
        {
            var config = Structure(version).ToV02Config(settings!);
            var trio = ClqV02BaselineFactory.Build(config);
            if (current  is not null) ClqV02WorkbookWriter.Write(current,  config.SheetName, trio.Current);
            if (template is not null) ClqV02WorkbookWriter.Write(template, config.SheetName, trio.Template);
            if (previous is not null) ClqV02WorkbookWriter.Write(previous, config.SheetName, trio.Previous);
        }
    }

    public static void Edit(string path, Action<IXLWorksheet> edit)
    {
        using var wb = new XLWorkbook(path);
        edit(wb.Worksheets.First());
        wb.Save();
    }

    /// <summary>Last year's answer of a question, in the previous response and as injected into the current one (F).</summary>
    public void SetPreviousAnswer(string answer, params int[] rows)
    {
        Edit(PreviousPath, ws => { foreach (var row in rows) ws.Cell(row, "H").Value = answer; });
        Edit(CurrentPath,  ws => { foreach (var row in rows) ws.Cell(row, "F").Value = answer; });
    }

    /// <summary>Runs the real task with the real reader and structure gate.</summary>
    public async Task<ValidationReport> Run(bool checkLastYearsAnswerColumn = true)
    {
        var reader = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
        IWorkflowTask task = Version == "v02"
            ? new ControlLevelQuestionValidationV02PrevV01Task(
                reader, StructureGateTestSupport.Strategies, NullLogger<ControlLevelQuestionValidationV02PrevV01Task>.Instance)
            : new ControlLevelQuestionValidationV01PrevV02Task(
                reader, StructureGateTestSupport.Strategies, NullLogger<ControlLevelQuestionValidationV01PrevV02Task>.Instance);
        var parameters = ClqTaskParameters.For(Version);
        parameters["previousStructureFullFilename"] = ClqTaskParameters.StructurePath(Previous);
        parameters["checkLastYearsAnswerColumn"] = checkLastYearsAnswerColumn ? "true" : "false";
        var reportPath = Path.Combine(dir, "report.json");

        var result = await TaskProbe.Run(task, new TaskExecutionContext(
            "validate",
            new Dictionary<string, string>
            {
                ["currentResponse"] = CurrentPath, ["emptyTemplate"] = TemplatePath, ["previousResponse"] = PreviousPath,
            },
            new Dictionary<string, string> { ["report"] = reportPath }, NullLogger.Instance, dir)
        {
            Parameters = parameters,
        });

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
    }

    public static async Task With(string version, Func<ClqCrossVersionFixture, Task> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-clq-cross-version", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { await body(new ClqCrossVersionFixture(version, dir).Write()); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}
