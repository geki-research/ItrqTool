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

// Task-level tests for GeneralDataValidation_v02_prev_v01: parameter/input/file guards, both config
// paths, the per-file structure-gate versions, a wiring smoke over a mocked reader, and cancellation.
// Workbook content comes from the mocked IExcelStructureReader; the files only need to exist.
public sealed class GeneralDataValidationV02PrevV01TaskTests
{
    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv02prevv01-tests", Guid.NewGuid().ToString("N"));

    private const string Sections = """
      "Sections":[{"HeaderRow":3,"FirstDataRow":4,"LastDataRow":9,"ExpectedName":"G-ST","MaterialChangeRequired":true}],
    """;

    private static string V02ConfigJson(string triggers = "[\"Yes\"]") => $$"""
    {
      "QuestionNumberColumn":"C","TextColumn":"D","GuidanceColumn":"E","RequestedTypeColumn":"F",
      "PreviousAnswerColumn":"G","AnswerColumn":"H","RequestedExplanationColumn":"I",
      "PreviousExplanationColumn":"J","CurrentExplanationColumn":"K","MaterialChangeColumn":"L",
      "HowExplanationColumn":"M","ProvidedByColumn":"P","XrefIdColumn":"R",
      "SheetName":"General Data",
      {{Sections}}
      "DeviationThreshold":0.25,
      "MaterialChangeExplanationTriggers":{{triggers}},
      "SeverityOverrides":{}
    }
    """;

    private static string V01ConfigJson(string xrefColumn = "Q", string overrides = "{}") => $$"""
    {
      "QuestionNumberColumn":"C","TextColumn":"D","GuidanceColumn":"E","RequestedTypeColumn":"F",
      "PreviousAnswerColumn":"G","AnswerColumn":"H","RequestedExplanationColumn":"I",
      "PreviousExplanationColumn":"J","CurrentExplanationColumn":"K","MaterialChangeColumn":"L",
      "ProvidedByColumn":"O","XrefIdColumn":"{{xrefColumn}}",
      "SheetName":"General Data",
      {{Sections}}
      "DeviationThreshold":0.25,
      "SeverityOverrides":{{overrides}}
    }
    """;

    // One section (G-ST) with one single-answer question. The v02 files key the xref in R and
    // provided-by in P; the v01 previous file keys them in Q and O.
    private static IReadOnlyList<ExcelRowStructure> Rows(bool v01) =>
    [
        new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = new("G-ST", null, null, null),
        }),
        new ExcelRowStructure(4, new Dictionary<string, ExcelCellStructure>
        {
            ["C"] = new("1", null, null, null),
            ["D"] = new("Headcount?", null, null, null),
            ["H"] = new("5", null, null, null),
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

    private sealed record Inputs(string Current, string Template, string Previous, string CurrentConfig, string PreviousConfig);

    private static Inputs WriteInputs(string dir, string? v02Config = null, string? v01Config = null)
    {
        var inputs = new Inputs(
            Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"),
            Path.Combine(dir, "gd-v02.json"), Path.Combine(dir, "gd-v01.json"));
        foreach (var path in new[] { inputs.Current, inputs.Template, inputs.Previous })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("General Data"); wb.SaveAs(path); }
        File.WriteAllText(inputs.CurrentConfig,  v02Config ?? V02ConfigJson());
        File.WriteAllText(inputs.PreviousConfig, v01Config ?? V01ConfigJson());
        return inputs;
    }

    private static IExcelStructureReader Reader(Inputs i)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(i.Current,  "General Data").Returns(Rows(v01: false));
        reader.ReadRows(i.Template, "General Data").Returns(Rows(v01: false));
        reader.ReadRows(i.Previous, "General Data").Returns(Rows(v01: true));
        reader.ReadCells(Arg.Any<string>(), "General Data", Arg.Any<IReadOnlyList<string>>()).Returns(DvCells());
        return reader;
    }

    private static IWorksheetStructureMediator Mediator(WorksheetStructureResult? result = null)
    {
        var mediator = Substitute.For<IWorksheetStructureMediator>();
        mediator.Verify(Arg.Any<string>(), Arg.Any<WorksheetSchemaRef>())
                .Returns(result ?? WorksheetStructureResult.Match());
        return mediator;
    }

    private static GeneralDataValidationV02PrevV01Task MakeTask(
        IExcelStructureReader reader, IWorksheetStructureMediator? mediator = null) =>
        new(reader, mediator ?? Mediator(), NullLogger<GeneralDataValidationV02PrevV01Task>.Instance);

    private static TaskExecutionContext Ctx(
        string dir, Inputs i, out string reportPath,
        bool withCurrentConfig = true, bool withPreviousConfig = true, bool withCurrentInput = true)
    {
        reportPath = Path.Combine(dir, "report.json");
        var inputPaths = new Dictionary<string, string>
        {
            ["emptyTemplate"]    = i.Template,
            ["previousResponse"] = i.Previous,
        };
        if (withCurrentInput) inputPaths["currentResponse"] = i.Current;

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (withCurrentConfig)  parameters["currentConfigurationFullFilename"]  = i.CurrentConfig;
        if (withPreviousConfig) parameters["previousConfigurationFullFilename"] = i.PreviousConfig;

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
    public Task ExecuteAsync_StructureGate_ChecksV02TwiceAndV01ForPrevious() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var mediator = Mediator();

        await MakeTask(Reader(i), mediator).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        mediator.Received(1).Verify(i.Current,  new WorksheetSchemaRef("gd", "v02"));
        mediator.Received(1).Verify(i.Template, new WorksheetSchemaRef("gd", "v02"));
        mediator.Received(1).Verify(i.Previous, new WorksheetSchemaRef("gd", "v01"));
    });

    [Fact]
    public Task ExecuteAsync_BothConfigParametersMissing_FailsWithOneErrorNamingBoth() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var ctx = Ctx(dir, i, out _, withCurrentConfig: false, withPreviousConfig: false);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>()).ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Required parameter(s) missing or empty: currentConfigurationFullFilename, previousConfigurationFullFilename.");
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
    public Task ExecuteAsync_PreviousConfigFileMissing_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        File.Delete(i.PreviousConfig);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith("File(s) not found: ").And.Contain("previousConfigurationFullFilename");
    });

    [Fact]
    public Task ExecuteAsync_CurrentConfigWithoutTriggers_FailsAsConfigurationError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, v02Config: V02ConfigJson(triggers: "[]"));

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Configuration error ({i.CurrentConfig})")
            .And.Contain("MaterialChangeExplanationTriggers must not be empty.");
    });

    [Fact]
    public Task ExecuteAsync_InvalidPreviousConfig_FailsAsConfigurationErrorOfThatFile() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, v01Config: V01ConfigJson(xrefColumn: ""));

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Configuration error ({i.PreviousConfig})").And.Contain("XrefIdColumn");
    });

    [Fact]
    public Task ExecuteAsync_SchemaAssetError_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var mediator = Mediator(WorksheetStructureResult.AssetError("schema gd-v02 missing"));

        var result = await MakeTask(Reader(i), mediator).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error &&
            m.Text == "Worksheet-structure schema asset error: schema gd-v02 missing");
    });

    [Fact]
    public Task ExecuteAsync_PreviousConfigOverrides_AreIgnoredWithWarning() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, v01Config: V01ConfigJson(overrides: "{\"input-cell.answer.missing\":\"Warning\"}"));

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Warning &&
            m.Text.Contains("gd-v01.json are ignored"));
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
}
