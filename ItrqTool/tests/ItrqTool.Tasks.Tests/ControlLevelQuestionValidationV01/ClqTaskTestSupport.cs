using ClosedXML.Excel; // test fixture creation only
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ItrqTool.Domain;
using ItrqTool.Tasks;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01;

/// <summary>
/// Shared fixtures for the CLQ validation task tests (v01 and v02): a synthetic CLQ structure file (header
/// row 2, one chapter, one section), the default task settings, the three empty input workbooks, a gate
/// strategy that records every call and reports a match, and the task context. Workbook content comes from
/// the mocked <see cref="IExcelStructureReader"/>; the files only need to exist.
/// </summary>
internal static class ClqTaskTestSupport
{
    public const string Sheet = "CLQ";

    /// <summary>The production letters of the roles that differ per version: v01 M/N, v02 K (stability), N/O.</summary>
    public static (string ProvidedBy, string XrefId) Letters(string version) =>
        version == "v01" ? ("M", "N") : ("N", "O");

    public static string Col(string role, string letter, string headerSuffix = "") => $$"""
      "{{role}}":{"column":"{{letter}}","header":"{{role}} header{{headerSuffix}}"}
    """;

    /// <summary>
    /// A CLQ structure file. Letters, the xref header text and the block rows are parameters, so a test can
    /// describe a previous year whose template differs in geometry from the current one.
    /// </summary>
    public static string StructureJson(
        string version, string text = "D", string? providedBy = null, string? xrefId = null,
        string headerSuffix = "", int chapterRow = 3, int sectionHeaderRow = 4, int lastDataRow = 6,
        string? omitRole = null)
    {
        var (p, x) = Letters(version);
        var roles = new List<string>
        {
            Col("text", text), Col("guidance", "E"), Col("previousAnswer", "F"), Col("previousExplanation", "G"),
            Col("answer", "H"), Col("strengths", "I"), Col("weaknesses", "J"),
        };
        if (version == "v02") roles.Add(Col("answerStability", "K"));
        roles.Add(Col("providedBy", providedBy ?? p));
        roles.Add(Col("xrefId", xrefId ?? x, headerSuffix));
        if (omitRole is not null) roles.RemoveAll(r => r.Contains($"\"{omitRole}\":"));

        return $$"""
        {
          "questionnaire":"clq","version":"{{version}}","formatVersion":1,"sheetName":"{{Sheet}}","headerRow":2,
          "columns":{ {{string.Join(",", roles)}} },
          "chapters":[{"row":{{chapterRow}},"expectedName":"Chapter 1"}],
          "sections":[{"headerRow":{{sectionHeaderRow}},"firstDataRow":{{sectionHeaderRow + 1}},"lastDataRow":{{lastDataRow}},"expectedName":"Section 1"}]
        }
        """;
    }

    /// <summary>The production-equivalent settings: answers 1–4 (plus N/A), stability Yes/No (v02), threshold 2.</summary>
    public static Dictionary<string, string> DefaultSettings(string version)
    {
        var settings = new Dictionary<string, string>
        {
            ["allowedAnswers"] = "1;2;3;4;N/A",
            ["deviationThreshold"] = "2",
            ["checkLastYearsAnswerColumn"] = "true",
        };
        if (version == "v02") settings["allowedStabilityAnswers"] = "Yes;No";
        return settings;
    }

    public sealed record Inputs(
        string Current, string Template, string Previous, string Structure, string PreviousStructure);

    /// <summary>
    /// Writes the three workbooks and the structure file(s). Without <paramref name="previousStructure"/>, both
    /// parameters name the same file (the single-structure behaviour).
    /// </summary>
    public static Inputs WriteInputs(
        string dir, string version, string? structure = null, string? previousStructure = null, bool createCurrent = true)
    {
        var structurePath = Path.Combine(dir, $"clq-{version}.json");
        var inputs = new Inputs(
            Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"),
            structurePath,
            previousStructure is null ? structurePath : Path.Combine(dir, $"clq-{version}-previous.json"));
        foreach (var path in new[] { inputs.Current, inputs.Template, inputs.Previous })
        {
            if (path == inputs.Current && !createCurrent) continue;
            using var wb = new XLWorkbook();
            wb.Worksheets.Add(Sheet);
            wb.SaveAs(path);
        }
        File.WriteAllText(inputs.Structure, structure ?? StructureJson(version));
        if (previousStructure is not null) File.WriteAllText(inputs.PreviousStructure, previousStructure);
        return inputs;
    }

    /// <summary>Records every gate call and reports a match, so a test reads no header cells.</summary>
    public sealed class CapturingStrategy : ISchemaVerificationStrategy
    {
        public List<(string FilePath, WorksheetStructureSchema Schema)> Calls { get; } = [];
        public int SchemaFormatVersion => 1;
        public WorksheetStructureResult Verify(
            WorksheetStructureSchema schema, IReadOnlyDictionary<string, ExcelCellStructure> headerCells, string filePath)
        {
            Calls.Add((filePath, schema));
            return WorksheetStructureResult.Match();
        }
    }

    public static IWorkflowTask MakeTask(
        string version, IExcelStructureReader reader, IEnumerable<ISchemaVerificationStrategy>? strategies = null)
    {
        strategies ??= [new CapturingStrategy()];
        return version == "v01"
            ? new ControlLevelQuestionValidationV01Task(reader, strategies, NullLogger<ControlLevelQuestionValidationV01Task>.Instance)
            : new ControlLevelQuestionValidationV02Task(reader, strategies, NullLogger<ControlLevelQuestionValidationV02Task>.Instance);
    }

    /// <summary>
    /// The task context. <paramref name="settings"/> replaces the default settings; the two structure-file
    /// parameters are added unless switched off.
    /// </summary>
    public static TaskExecutionContext Ctx(
        string dir, string version, Inputs i, out string reportPath, Dictionary<string, string>? settings = null,
        bool withStructure = true, bool withPreviousStructure = true, ILogger? logger = null,
        bool withCurrentInput = true)
    {
        reportPath = Path.Combine(dir, "report.json");
        var parameters = new Dictionary<string, string>(settings ?? DefaultSettings(version), StringComparer.OrdinalIgnoreCase);
        if (withStructure) parameters["currentStructureFullFilename"] = i.Structure;
        if (withPreviousStructure) parameters["previousStructureFullFilename"] = i.PreviousStructure;

        var inputPaths = new Dictionary<string, string>
        {
            ["emptyTemplate"]    = i.Template,
            ["previousResponse"] = i.Previous,
        };
        if (withCurrentInput) inputPaths["currentResponse"] = i.Current;

        return new TaskExecutionContext(
            TaskId: "validate",
            InputPaths: inputPaths,
            OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
            Logger: logger ?? NullLogger.Instance,
            WorkingDirectory: dir)
        {
            Parameters = parameters
        };
    }

    public static async Task InTempDir(string prefix, Func<string, Task> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), prefix, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { await body(dir); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}
