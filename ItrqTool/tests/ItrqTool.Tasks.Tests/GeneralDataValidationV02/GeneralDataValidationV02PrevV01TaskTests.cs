using ClosedXML.Excel; // test fixture creation only
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV02;

// Task-level tests for GeneralDataValidation_v02_prev_v01: parameter/input/file guards, both structure
// files, the task settings, the per-file structure-gate versions (headers taken from the structure
// files), a wiring smoke over a mocked reader, and cancellation. Workbook content comes from the mocked
// IExcelStructureReader; the files only need to exist.
public sealed class GeneralDataValidationV02PrevV01TaskTests
{
    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv02prevv01-tests", Guid.NewGuid().ToString("N"));

    private const string Sections = """
      "sections":[{"headerRow":3,"firstDataRow":4,"lastDataRow":9,"expectedName":"G-ST","materialChangeRequired":true}]
    """;

    private static string Col(string role, string letter) => $$"""
      "{{role}}":{"column":"{{letter}}","header":"{{role}} header"}
    """;

    private static string V02StructureJson(string version = "v02") => $$"""
    {
      "questionnaire":"gd","version":"{{version}}","formatVersion":1,"sheetName":"General Data","headerRow":2,
      "columns":{
        {{Col("questionNumber","C")}},{{Col("text","D")}},{{Col("guidance","E")}},{{Col("requestedType","F")}},
        {{Col("previousAnswer","G")}},{{Col("answer","H")}},{{Col("requestedExplanation","I")}},
        {{Col("previousExplanation","J")}},{{Col("currentExplanation","K")}},{{Col("materialChange","L")}},
        {{Col("howExplanation","M")}},{{Col("providedBy","P")}},{{Col("xrefId","R")}}
      },
      {{Sections}}
    }
    """;

    private static string V01StructureJson(string xrefColumn = "Q") => $$"""
    {
      "questionnaire":"gd","version":"v01","formatVersion":1,"sheetName":"General Data","headerRow":2,
      "columns":{
        {{Col("questionNumber","C")}},{{Col("text","D")}},{{Col("guidance","E")}},{{Col("requestedType","F")}},
        {{Col("previousAnswer","G")}},{{Col("answer","H")}},{{Col("requestedExplanation","I")}},
        {{Col("previousExplanation","J")}},{{Col("currentExplanation","K")}},{{Col("materialChange","L")}},
        {{Col("providedBy","O")}},{{Col("xrefId",xrefColumn)}}
      },
      {{Sections}}
    }
    """;

    // One section (G-ST) with one single-answer question. The v02 files key the xref in R and
    // provided-by in P; the v01 previous file keys them in Q and O.
    private static IReadOnlyList<ExcelRowStructure> Rows(bool v01, string answer = "5", string header = "G-ST") =>
    [
        new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = new(header, null, null, null),
        }),
        new ExcelRowStructure(4, new Dictionary<string, ExcelCellStructure>
        {
            ["C"] = new("1", null, null, null),
            ["D"] = new("Headcount?", null, null, null),
            ["H"] = new(answer, null, null, null),
            ["L"] = new("No", null, null, null),
            [v01 ? "O" : "P"] = new("Unit-A", null, null, null),
            [v01 ? "Q" : "R"] = new("G-ST-01:A-01", null, null, null),
        }),
    ];

    private static IReadOnlyDictionary<string, ExcelCellStructure> DvCells() =>
        new Dictionary<string, ExcelCellStructure>
        {
            ["H4"] = new("5", "WholeNumber", "0", null, "EqualOrGreaterThan", NativeValue: 5.0),
            ["L4"] = new("No", "List", "\"No,Yes\"", null),
        };

    private sealed record Inputs(string Current, string Template, string Previous, string CurrentStructure, string PreviousStructure);

    private static Inputs WriteInputs(string dir, string? v02Structure = null, string? v01Structure = null)
    {
        var inputs = new Inputs(
            Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"),
            Path.Combine(dir, "gd-v02.json"), Path.Combine(dir, "gd-v01.json"));
        foreach (var path in new[] { inputs.Current, inputs.Template, inputs.Previous })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("General Data"); wb.SaveAs(path); }
        File.WriteAllText(inputs.CurrentStructure,  v02Structure ?? V02StructureJson());
        File.WriteAllText(inputs.PreviousStructure, v01Structure ?? V01StructureJson());
        return inputs;
    }

    private static IExcelStructureReader Reader(Inputs i, string currentAnswer = "5", string templateHeader = "G-ST")
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(i.Current,  "General Data").Returns(Rows(v01: false, currentAnswer));
        reader.ReadRows(i.Template, "General Data").Returns(Rows(v01: false, header: templateHeader));
        reader.ReadRows(i.Previous, "General Data").Returns(Rows(v01: true));
        reader.ReadCells(Arg.Any<string>(), "General Data", Arg.Any<IReadOnlyList<string>>()).Returns(DvCells());
        return reader;
    }

    // Stands in for the header verification: records which schema each file was checked against and
    // answers with a fixed result (headers are covered by the gate parity and mediator tests).
    private sealed class CapturingStrategy(WorksheetStructureResult? result = null) : ISchemaVerificationStrategy
    {
        public List<(string FilePath, WorksheetStructureSchema Schema)> Calls { get; } = [];
        public int SchemaFormatVersion => 1;
        public WorksheetStructureResult Verify(
            WorksheetStructureSchema schema, IReadOnlyDictionary<string, ExcelCellStructure> headerCells, string filePath)
        {
            Calls.Add((filePath, schema));
            return result ?? WorksheetStructureResult.Match();
        }
    }

    private static GeneralDataValidationV02PrevV01Task MakeTask(
        IExcelStructureReader reader, IEnumerable<ISchemaVerificationStrategy>? strategies = null) =>
        new(reader, strategies ?? [new CapturingStrategy()], NullLogger<GeneralDataValidationV02PrevV01Task>.Instance);

    private static TaskExecutionContext Ctx(
        string dir, Inputs i, out string reportPath,
        bool withCurrentStructure = true, bool withPreviousStructure = true, bool withCurrentInput = true,
        Dictionary<string, string>? settings = null)
    {
        reportPath = Path.Combine(dir, "report.json");
        var inputPaths = new Dictionary<string, string>
        {
            ["emptyTemplate"]    = i.Template,
            ["previousResponse"] = i.Previous,
        };
        if (withCurrentInput) inputPaths["currentResponse"] = i.Current;

        var parameters = new Dictionary<string, string>(
            settings ?? new Dictionary<string, string>
            {
                ["deviationThreshold"] = "0.25",
                ["materialChangeExplanationTriggers"] = "Yes",
            },
            StringComparer.OrdinalIgnoreCase);
        if (withCurrentStructure)  parameters["currentStructureFullFilename"]  = i.CurrentStructure;
        if (withPreviousStructure) parameters["previousStructureFullFilename"] = i.PreviousStructure;

        return new TaskExecutionContext(
            TaskId: "validate",
            InputPaths: inputPaths,
            OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
            Logger: NullLogger.Instance,
            WorkingDirectory: dir)
        {
            Parameters = parameters
        };
    }

    private static async Task InTempDir(Func<string, Task> body)
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try { await body(dir); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void TaskType_IsCorrectString()
    {
        MakeTask(Substitute.For<IExcelStructureReader>()).TaskType
            .Should().Be("GeneralDataValidation_v02_prev_v01");
    }

    [Fact]
    public Task ExecuteAsync_ConsistentMixedVersionInputs_WritesEmptyReport_Succeeds() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Sheet.Should().Be("General Data");
        report.TaskType.Should().Be("GeneralDataValidation_v02_prev_v01");
        report.Findings.Should().BeEmpty("the three workbooks agree and the v01 previous lifts cleanly");
        report.Halted.Should().BeNull();
    });

    [Fact]
    public Task ExecuteAsync_StructureGate_ChecksV02TwiceAndV01ForPrevious_WithHeadersFromTheStructureFiles() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var strategy = new CapturingStrategy();

        await MakeTask(Reader(i), [strategy]).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        strategy.Calls.Select(c => (c.FilePath, c.Schema.Questionnaire, c.Schema.QuestionnaireVersion))
            .Should().Equal(
                (i.Current,  "gd", "v02"),
                (i.Template, "gd", "v02"),
                (i.Previous, "gd", "v01"));
        strategy.Calls[0].Schema.Columns.Select(c => c.Column)
            .Should().Equal("C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "P", "R");
        strategy.Calls[0].Schema.Columns.Single(c => c.Column == "M").CanonicalHeader
            .Should().Be("howExplanation header");
        strategy.Calls[2].Schema.Columns.Select(c => c.Column)
            .Should().Equal("C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "O", "Q");
    });

    [Fact]
    public Task ExecuteAsync_BothStructureParametersMissing_FailsWithOneErrorNamingBoth() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var ctx = Ctx(dir, i, out _, withCurrentStructure: false, withPreviousStructure: false);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>()).ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Required parameter(s) missing or empty: currentStructureFullFilename, previousStructureFullFilename.");
    });

    [Fact]
    public Task ExecuteAsync_MissingInputKey_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var ctx = Ctx(dir, i, out _, withCurrentInput: false);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>()).ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error && m.Text.Contains("currentResponse"));
    });

    [Fact]
    public Task ExecuteAsync_PreviousStructureFileMissing_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        File.Delete(i.PreviousStructure);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith("File(s) not found: ").And.Contain("previousStructureFullFilename");
    });

    [Fact]
    public Task ExecuteAsync_TriggersParameterMissing_FailsAsParameterError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var settings = new Dictionary<string, string> { ["deviationThreshold"] = "0.25" };

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Invalid task parameter(s): materialChangeExplanationTriggers is required.");
    });

    [Fact]
    public Task ExecuteAsync_InvalidPreviousStructure_FailsAsStructureErrorOfThatFile() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, v01Structure: V01StructureJson(xrefColumn: ""));

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.PreviousStructure})").And.Contain("columns.xrefId.column must not be empty.");
    });

    [Fact]
    public Task ExecuteAsync_V01StructureGivenAsCurrent_FailsAsStructureError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, v02Structure: V01StructureJson());

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.CurrentStructure})")
            .And.Contain("version must be 'v02' (found 'v01').")
            .And.Contain("columns.howExplanation is required.");
    });

    [Fact]
    public Task ExecuteAsync_NoVerificationStrategy_FailsAsSchemaAssetError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i), []).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error &&
            m.Text == "Worksheet-structure schema asset error: Unsupported schemaFormatVersion 1 for gd-v02.");
    });

    [Fact]
    public Task ExecuteAsync_HeaderMismatch_FindingIsPrependedAndTaskSucceeds() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var mismatch = new ValidationFinding(ValidationCheck.Structure, FindingEvaluation.Fatal, "R2",
            null, null, null, null, "structure.unexpected-worksheet-structure: test");

        var result = await MakeTask(Reader(i), [new CapturingStrategy(WorksheetStructureResult.Mismatch([mismatch]))])
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().HaveCount(3, "one mismatch finding per checked workbook");
        report.Findings.Should().OnlyContain(f => f.CheckResult == mismatch.CheckResult);
    });

    [Fact]
    public Task ExecuteAsync_SeverityOverrideParameter_IsApplied() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var settings = new Dictionary<string, string>
        {
            ["deviationThreshold"] = "0.25",
            ["materialChangeExplanationTriggers"] = "Yes",
            ["severityOverrides"] = "input-cell.answer.missing=Warning",
        };

        var result = await MakeTask(Reader(i, currentAnswer: ""))
            .ExecuteAsync(Ctx(dir, i, out var reportPath, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().ContainSingle(f => f.CellAddresses == "H4" && f.Check == ValidationCheck.MissingResponse)
            .Which.Evaluation.Should().Be(FindingEvaluation.Warning);
    });

    [Fact]
    public Task ExecuteAsync_AlreadyCancelledToken_Throws() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () => await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    });

    // ── allowed-empty answers (optional allowedEmptyAnswersFullFilename) ─────────────────────────

    private static string AllowedEmptyJson(string version, params string[] answers) =>
        "{\"questionnaire\":\"gd\",\"version\":\"" + version + "\",\"allowedEmptyAnswers\":[" +
        string.Join(",", answers.Select(a => "{\"answer\":\"" + a + "\"}")) + "]}";

    private static Dictionary<string, string> SettingsWithList(string listPath) => new()
    {
        ["deviationThreshold"] = "0.25",
        ["materialChangeExplanationTriggers"] = "Yes",
        ["allowedEmptyAnswersFullFilename"] = listPath,
    };

    private static async Task<(TaskResult Result, string ReportPath)> RunWithList(
        string dir, Inputs i, string listJson, IExcelStructureReader reader,
        IEnumerable<ISchemaVerificationStrategy>? strategies = null)
    {
        var listPath = Path.Combine(dir, "allowed-empty.json");
        await File.WriteAllTextAsync(listPath, listJson);
        var result = await MakeTask(reader, strategies)
            .ExecuteAsync(Ctx(dir, i, out var reportPath, settings: SettingsWithList(listPath)), CancellationToken.None);
        return (result, reportPath);
    }

    [Fact]
    public Task ExecuteAsync_ListedAnswerLeftEmpty_IsNotReported() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var (result, reportPath) = await RunWithList(dir, i, AllowedEmptyJson("v02", "G-ST-01:A-01"),
            Reader(i, currentAnswer: ""));

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().BeEmpty("the only blank answer is on the allowed-empty list");
    });

    [Fact]
    public Task ExecuteAsync_AllowedEmptyListFileMissing_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>()).ExecuteAsync(
            Ctx(dir, i, out _, settings: SettingsWithList(Path.Combine(dir, "nope.json"))), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith("File(s) not found: ").And.Contain("allowedEmptyAnswersFullFilename");
    });

    [Fact]
    public Task ExecuteAsync_AllowedEmptyListForThePreviousVersion_FailsAsFileError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var (result, _) = await RunWithList(dir, i, AllowedEmptyJson("v01", "G-ST-01:A-01"), Reader(i));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith("Allowed-empty answers file error (")
            .And.Contain("version must be 'v02' to match the structure file (found 'v01').");
    });

    [Fact]
    public Task ExecuteAsync_ListedAnswerNotInTemplate_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var (result, _) = await RunWithList(dir, i,
            AllowedEmptyJson("v02", "G-ST-01:A-01", "G-ST-99:A-01", "G-ST-01"), Reader(i));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error).Which.Text.Should()
            .EndWith("not in the empty template: G-ST-99:A-01, G-ST-01.");
    });

    [Fact]
    public Task ExecuteAsync_UnknownListedAnswer_IsNotCheckedWhenTheSectionHeaderGateHalts() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var (result, reportPath) = await RunWithList(dir, i, AllowedEmptyJson("v02", "G-ST-99:A-01"),
            Reader(i, templateHeader: "Renamed"));

        result.Succeeded.Should().BeTrue("the run halts on the header mismatch before the list is compared");
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Halted.Should().BeTrue();
    });

    [Fact]
    public Task ExecuteAsync_UnknownListedAnswer_IsNotCheckedWhenTheStructureGateMismatches() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var mismatch = new ValidationFinding(ValidationCheck.Structure, FindingEvaluation.Fatal, "R2",
            null, null, null, null, "structure.unexpected-worksheet-structure: test");

        var (result, _) = await RunWithList(dir, i, AllowedEmptyJson("v02", "G-ST-99:A-01"), Reader(i),
            [new CapturingStrategy(WorksheetStructureResult.Mismatch([mismatch]))]);

        result.Succeeded.Should().BeTrue("the template failed the structure gate, so the list is not compared");
    });
}
