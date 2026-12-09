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

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV01;

// Task-level tests for GeneralDataValidation_v01: parameter/input/file guards, the structure file, the
// task settings, the structure gate (headers taken from the structure file), a wiring smoke over a
// mocked reader, and cancellation. Workbook content comes from the mocked IExcelStructureReader; the
// files only need to exist.
public sealed class GeneralDataValidationV01TaskTests
{
    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv01-task-tests", Guid.NewGuid().ToString("N"));

    private static string Col(string role, string letter) => $$"""
      "{{role}}":{"column":"{{letter}}","header":"{{role}} header"}
    """;

    private static string StructureJson(string version = "v01", string extraColumn = "") => $$"""
    {
      "questionnaire":"gd","version":"{{version}}","formatVersion":1,"sheetName":"General Data","headerRow":2,
      "columns":{
        {{Col("questionNumber","C")}},{{Col("text","D")}},{{Col("guidance","E")}},{{Col("requestedType","F")}},
        {{Col("previousAnswer","G")}},{{Col("answer","H")}},{{Col("requestedExplanation","I")}},
        {{Col("previousExplanation","J")}},{{Col("currentExplanation","K")}},{{Col("materialChange","L")}},
        {{extraColumn}}{{Col("providedBy","O")}},{{Col("xrefId","Q")}}
      },
      "sections":[{"headerRow":3,"firstDataRow":4,"lastDataRow":9,"expectedName":"G-ST","materialChangeRequired":true}]
    }
    """;

    private static IReadOnlyList<ExcelRowStructure> Rows(string answer = "5") =>
    [
        new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure> { ["D"] = new("G-ST", null, null, null) }),
        new ExcelRowStructure(4, new Dictionary<string, ExcelCellStructure>
        {
            ["C"] = new("1", null, null, null),
            ["D"] = new("Headcount?", null, null, null),
            ["H"] = new(answer, null, null, null),
            ["L"] = new("No", null, null, null),
            ["O"] = new("Unit-A", null, null, null),
            ["Q"] = new("G-ST-01:A-01", null, null, null),
        }),
    ];

    private sealed record Inputs(string Current, string Template, string Previous, string Structure);

    private static Inputs WriteInputs(string dir, string? structure = null)
    {
        var inputs = new Inputs(
            Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"),
            Path.Combine(dir, "gd-v01.json"));
        foreach (var path in new[] { inputs.Current, inputs.Template, inputs.Previous })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("General Data"); wb.SaveAs(path); }
        File.WriteAllText(inputs.Structure, structure ?? StructureJson());
        return inputs;
    }

    private static IExcelStructureReader Reader(string? currentPath = null, string currentAnswer = "5")
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(Arg.Any<string>(), "General Data").Returns(Rows());
        if (currentPath is not null)
            reader.ReadRows(currentPath, "General Data").Returns(Rows(currentAnswer));
        reader.ReadCells(Arg.Any<string>(), "General Data", Arg.Any<IReadOnlyList<string>>())
            .Returns(new Dictionary<string, ExcelCellStructure>
            {
                ["H4"] = new("5", "WholeNumber", "0", null, "EqualOrGreaterThan", NativeValue: 5.0),
                ["L4"] = new("No", "List", "\"No,Yes\"", null),
            });
        return reader;
    }

    private sealed class CapturingStrategy : ISchemaVerificationStrategy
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

    private static GeneralDataValidationV01Task MakeTask(
        IExcelStructureReader reader, IEnumerable<ISchemaVerificationStrategy>? strategies = null) =>
        new(reader, strategies ?? [new CapturingStrategy()], NullLogger<GeneralDataValidationV01Task>.Instance);

    private static TaskExecutionContext Ctx(
        string dir, Inputs i, out string reportPath, bool withStructure = true, Dictionary<string, string>? settings = null)
    {
        reportPath = Path.Combine(dir, "report.json");
        var parameters = new Dictionary<string, string>(
            settings ?? new Dictionary<string, string> { ["deviationThreshold"] = "0.25" },
            StringComparer.OrdinalIgnoreCase);
        if (withStructure) parameters["structureFullFilename"] = i.Structure;

        return new TaskExecutionContext(
            TaskId: "validate",
            InputPaths: new Dictionary<string, string>
            {
                ["currentResponse"]  = i.Current,
                ["emptyTemplate"]    = i.Template,
                ["previousResponse"] = i.Previous,
            },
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
        MakeTask(Substitute.For<IExcelStructureReader>()).TaskType.Should().Be("GeneralDataValidation_v01");
    }

    [Fact]
    public Task ExecuteAsync_ConsistentInputs_WritesEmptyReport_Succeeds() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader()).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Sheet.Should().Be("General Data");
        report.TaskType.Should().Be("GeneralDataValidation_v01");
        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    [Fact]
    public Task ExecuteAsync_StructureGate_ChecksAllThreeFilesAgainstTheStructureFileHeaders() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var strategy = new CapturingStrategy();

        await MakeTask(Reader(), [strategy]).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        strategy.Calls.Select(c => (c.FilePath, c.Schema.Questionnaire, c.Schema.QuestionnaireVersion))
            .Should().Equal((i.Current, "gd", "v01"), (i.Template, "gd", "v01"), (i.Previous, "gd", "v01"));
        strategy.Calls[0].Schema.Columns.Select(c => c.Column)
            .Should().Equal("C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "O", "Q");
        strategy.Calls[0].Schema.Columns.Single(c => c.Column == "Q").CanonicalHeader.Should().Be("xrefId header");
    });

    [Fact]
    public Task ExecuteAsync_StructureParameterMissing_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _, withStructure: false), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Required parameter missing or empty: structureFullFilename.");
    });

    [Fact]
    public Task ExecuteAsync_InvalidTaskParameters_FailWithOneMessageListingEveryProblem() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var settings = new Dictionary<string, string> { ["materialChangeExplanationTriggers"] = "Yes" };

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Invalid task parameter(s): deviationThreshold is required. " +
            "materialChangeExplanationTriggers is not used by this task; remove it.");
    });

    [Fact]
    public Task ExecuteAsync_V02StructureFile_FailsAsStructureError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, StructureJson(version: "v02",
            extraColumn: """ "howExplanation":{"column":"M","header":""}, """));

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.Structure})")
            .And.Contain("version must be 'v01' (found 'v02').")
            .And.Contain("columns.howExplanation is not part of GD v01.");
    });

    [Fact]
    public Task ExecuteAsync_NoVerificationStrategy_FailsAsSchemaAssetError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(), []).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error &&
            m.Text == "Worksheet-structure schema asset error: Unsupported schemaFormatVersion 1 for gd-v01.");
    });

    [Fact]
    public Task ExecuteAsync_AlreadyCancelledToken_Throws() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () => await MakeTask(Reader()).ExecuteAsync(Ctx(dir, i, out _), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    });

    // ── allowed-empty answers (optional allowedEmptyAnswersFullFilename) ─────────────────────────

    private static async Task<(TaskResult Result, string ReportPath)> RunWithList(
        string dir, Inputs i, string listJson, IExcelStructureReader reader)
    {
        var listPath = Path.Combine(dir, "allowed-empty.json");
        await File.WriteAllTextAsync(listPath, listJson);
        var settings = new Dictionary<string, string>
        {
            ["deviationThreshold"] = "0.25",
            ["allowedEmptyAnswersFullFilename"] = listPath,
        };
        var result = await MakeTask(reader)
            .ExecuteAsync(Ctx(dir, i, out var reportPath, settings: settings), CancellationToken.None);
        return (result, reportPath);
    }

    [Fact]
    public Task ExecuteAsync_ListedAnswerLeftEmpty_IsNotReported() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var (result, reportPath) = await RunWithList(dir, i,
            """{ "questionnaire": "gd", "version": "v01", "allowedEmptyAnswers": [ { "answer": "G-ST-01:A-01" } ] }""",
            Reader(i.Current, currentAnswer: ""));

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().BeEmpty("the only blank answer is on the allowed-empty list");
    });

    [Fact]
    public Task ExecuteAsync_UnlistedAnswerLeftEmpty_IsStillReported() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var (result, reportPath) = await RunWithList(dir, i,
            """{ "questionnaire": "gd", "version": "v01", "allowedEmptyAnswers": [] }""",
            Reader(i.Current, currentAnswer: ""));

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().ContainSingle(f => f.CellAddresses == "H4" && f.Check == ValidationCheck.MissingResponse);
    });

    [Fact]
    public Task ExecuteAsync_ListedAnswerNotInTemplate_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var (result, _) = await RunWithList(dir, i,
            """{ "questionnaire": "gd", "version": "v01", "allowedEmptyAnswers": [ { "answer": "G-XX-01" } ] }""",
            Reader());

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error).Which.Text.Should()
            .StartWith("Allowed-empty answers file error (").And.EndWith("not in the empty template: G-XX-01.");
    });
}
