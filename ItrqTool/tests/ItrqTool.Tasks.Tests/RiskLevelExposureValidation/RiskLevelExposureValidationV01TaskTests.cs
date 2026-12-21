using ClosedXML.Excel; // test fixture creation only
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;
using static ItrqTool.Tasks.Tests.RiskLevelExposureValidation.RleTestData;

namespace ItrqTool.Tasks.Tests.RiskLevelExposureValidation;

// Task-level tests for RiskLevelExposureValidation_v01: parameter/input/file guards, the two structure
// files, severity overrides, the structure gate (headers from the structure files), the domain-header
// gate, the checks wired end to end over a mocked reader, and cancellation. Workbook content comes from
// the mocked IExcelStructureReader; the files only need to exist.
public sealed class RiskLevelExposureValidationV01TaskTests
{
    private const string Sheet = "IT Risk Level Assessment";
    private const string Security = "IT security risk";
    private const string Change = "IT change risk";

    private sealed record Inputs(
        string Current, string Template, string Previous, string Structure, string PreviousStructure);

    // Without previousStructure, both parameters name the same file.
    private static Inputs WriteInputs(string dir, string? structure = null, string? previousStructure = null)
    {
        var structurePath = Path.Combine(dir, "rle-v01.json");
        var i = new Inputs(
            Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"),
            structurePath,
            previousStructure is null ? structurePath : Path.Combine(dir, "rle-v01-previous.json"));
        foreach (var path in new[] { i.Current, i.Template, i.Previous })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add(Sheet); wb.SaveAs(path); }
        File.WriteAllText(i.Structure, structure ?? StructureJson());
        if (previousStructure is not null) File.WriteAllText(i.PreviousStructure, previousStructure);
        return i;
    }

    /// <summary>Domains at rows 3 (Security) and 5 (Change); answers on 4 and 6.</summary>
    private static Dictionary<string, ExcelCellStructure> Cells(
        string? securityAnswer = "2", string? changeAnswer = "3", string? securityExplanation = "why",
        string securityName = Security) => new()
    {
        ["D3"] = Text(securityName),
        ["G4"] = ListCell(securityAnswer ?? ""), ["H4"] = Text(securityExplanation ?? ""), ["K4"] = Text("Unit-A"),
        ["D5"] = Text(Change),
        ["G6"] = ListCell(changeAnswer ?? ""), ["H6"] = Text("because"), ["K6"] = Text("Unit-B"),
    };

    private static IExcelStructureReader Reader(
        Inputs i,
        Dictionary<string, ExcelCellStructure>? current = null,
        Dictionary<string, ExcelCellStructure>? template = null,
        Dictionary<string, ExcelCellStructure>? previous = null)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadCells(i.Current, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(current ?? Cells());
        reader.ReadCells(i.Template, Sheet, Arg.Any<IReadOnlyList<string>>())
            .Returns(template ?? Cells(securityAnswer: null, changeAnswer: null, securityExplanation: null));
        reader.ReadCells(i.Previous, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(previous ?? Cells());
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

    private static RiskLevelExposureValidationV01Task MakeTask(
        IExcelStructureReader reader, IEnumerable<ISchemaVerificationStrategy>? strategies = null) =>
        new(reader, strategies ?? [new CapturingStrategy()], NullLogger<RiskLevelExposureValidationV01Task>.Instance);

    private static TaskExecutionContext Ctx(
        string dir, Inputs i, out string reportPath, Dictionary<string, string>? extra = null,
        bool withStructure = true, bool withPreviousStructure = true)
    {
        reportPath = Path.Combine(dir, "report.json");
        var parameters = new Dictionary<string, string>(extra ?? [], StringComparer.OrdinalIgnoreCase);
        if (withStructure) parameters["currentStructureFullFilename"] = i.Structure;
        if (withPreviousStructure) parameters["previousStructureFullFilename"] = i.PreviousStructure;

        return new TaskExecutionContext(
            TaskId: "validate",
            InputPaths: new Dictionary<string, string>
            {
                ["currentResponse"] = i.Current, ["emptyTemplate"] = i.Template, ["previousResponse"] = i.Previous,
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
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-rlev01-task-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { await body(dir); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static async Task<ValidationReport> Report(string path) =>
        ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(path));

    [Fact]
    public void TaskType_IsCorrectString() =>
        MakeTask(Substitute.For<IExcelStructureReader>()).TaskType.Should().Be("RiskLevelExposureValidation_v01");

    [Fact]
    public Task ExecuteAsync_CleanTrio_WritesEmptyReport() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        var report = await Report(reportPath);
        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be("RiskLevelExposureValidation_v01");
        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    [Fact]
    public Task ExecuteAsync_BlankAnswerAndExplanation_AreReported() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i, current: Cells(securityAnswer: null, securityExplanation: null));

        await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Select(f => (f.CellAddresses, f.Check, f.Evaluation, f.QuestionText, f.ProvidedBy, f.CheckResult))
            .Should().Equal(
                ("G4", ValidationCheck.MissingResponse, FindingEvaluation.Error, Security, "Unit-A", "IT security risk: Missing data (risk level)."),
                ("H4", ValidationCheck.MissingResponse, FindingEvaluation.Error, Security, "Unit-A", "IT security risk: Missing data (explanation)."));
    });

    [Fact]
    public Task ExecuteAsync_Findings_RequestedData_IsNotApplicable() => InTempDir(async dir =>
    {
        // RLE has no requested-type column: every finding carries the default "N/A".
        var i = WriteInputs(dir);
        var reader = Reader(i, current: Cells(securityAnswer: null, securityExplanation: null));

        await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().HaveCount(2)
            .And.OnlyContain(f => f.RequestedData == "N/A");
    });

    [Fact]
    public Task ExecuteAsync_RequestedDataNotApplicableParameter_ReplacesNA() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i, current: Cells(securityAnswer: null, securityExplanation: null));
        var extra = new Dictionary<string, string> { ["requestedDataNotApplicable"] = "-" };

        await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath, extra), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().HaveCount(2)
            .And.OnlyContain(f => f.RequestedData == "-");
    });

    [Fact]
    public Task ExecuteAsync_DomainHeaderMismatch_RequestedData_IsTheParameterText() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i, current: Cells(securityName: "IT sec risk"));
        var extra = new Dictionary<string, string> { ["requestedDataNotApplicable"] = "-" };

        await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath, extra), CancellationToken.None);

        var report = await Report(reportPath);
        report.Halted.Should().BeTrue();
        report.Findings.Should().NotBeEmpty().And.OnlyContain(f => f.RequestedData == "-");
    });

    [Fact]
    public Task ExecuteAsync_AnswerNotInTheTemplateList_IsReported() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i, current: Cells(securityAnswer: "5"), previous: Cells(securityAnswer: "5"));

        await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.CellAddresses == "G4" && f.Check == ValidationCheck.InputConformance);
    });

    [Fact]
    public Task ExecuteAsync_ChangedRiskLevel_SeverityOverride_RaisesItToWarning() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i, previous: Cells(securityAnswer: "1"));
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "cross-year.answer-changed=Warning" };

        await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath, extra), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.CellAddresses == "G4" && f.Check == ValidationCheck.Deviation && f.Evaluation == FindingEvaluation.Warning &&
            f.CheckResult == "IT security risk: Answer at G4 changed from 1 (previous year) to 2.");
    });

    [Fact]
    public Task ExecuteAsync_ChangedRiskLevel_DefaultsToInformation() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        await MakeTask(Reader(i, previous: Cells(securityAnswer: "1")))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().ContainSingle()
            .Which.Evaluation.Should().Be(FindingEvaluation.Information);
    });

    // The previous year's file lists only IT change risk, one row lower (row 4, answer row 5).
    [Fact]
    public Task ExecuteAsync_PreviousReadWithItsOwnStructure_ComparesOnlyItsDomains() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, previousStructure: StructureJson(domains: """{"row":4,"name":"IT change risk"}"""));
        var previous = new Dictionary<string, ExcelCellStructure>
        {
            ["D4"] = Text(Change), ["G5"] = ListCell("1"), ["H5"] = Text("old"),
        };

        await MakeTask(Reader(i, current: Cells(securityAnswer: "4"), previous: previous))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.CellAddresses == "G6" && f.CheckResult == "IT change risk: Answer at G6 changed from 1 (previous year) to 3.");
    });

    [Fact]
    public Task ExecuteAsync_WrongDomainName_HaltsWithOnlyTheGateFinding() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i, current: Cells(securityAnswer: null),
            template: Cells(securityAnswer: null, changeAnswer: null, securityExplanation: null, securityName: "IT safety risk"));

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = await Report(reportPath);
        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.CellAddresses == "D3" && f.Evaluation == FindingEvaluation.Fatal &&
            f.CheckResult.StartsWith("Domain name in the empty template at D3 does not match") &&
            f.CheckResult.EndsWith("\nActual: IT\u00B7safety\u00B7risk"));
    });

    [Fact]
    public Task ExecuteAsync_StructureGate_ChecksEachWorkbookAgainstItsOwnStructureFile() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, previousStructure: StructureJson(headerSuffix: " 2024"));
        var strategy = new CapturingStrategy();

        await MakeTask(Reader(i), [strategy]).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        strategy.Calls.Select(c => (c.FilePath, c.Schema.Questionnaire, c.Schema.QuestionnaireVersion)).Should().Equal(
            (i.Current, "rle", "v01"), (i.Template, "rle", "v01"), (i.Previous, "rle", "v01"));
        strategy.Calls.Select(c => c.Schema.Columns.Single(col => col.Column == "D").CanonicalHeader)
            .Should().Equal("domain header", "domain header", "domain header 2024");
    });

    [Fact]
    public Task ExecuteAsync_NoVerificationStrategy_FailsAsSchemaAssetError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i), []).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Worksheet-structure schema asset error: Unsupported schemaFormatVersion 1 for rle-v01.");
    });

    [Fact]
    public Task ExecuteAsync_StructureParametersMissing_FailNamingBoth() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _, withStructure: false, withPreviousStructure: false), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Required parameter(s) missing or empty: currentStructureFullFilename, previousStructureFullFilename.");
    });

    [Fact]
    public Task ExecuteAsync_InvalidSeverity_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "cross-year.answer-changed=Loud" };

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _, extra), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith(
            "Invalid task parameter(s): severityOverrides entry 'cross-year.answer-changed=Loud': 'Loud' is not a severity");
    });

    [Fact]
    public Task ExecuteAsync_UnknownOverrideId_FailsBeforeReadingAnyWorkbook() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "cross-year.answer-deviation=Warning" };

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out _, extra), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Invalid task parameter(s): severityOverrides names unknown finding id(s): cross-year.answer-deviation.");
        reader.ReceivedCalls().Should().BeEmpty();
    });

    [Fact]
    public Task ExecuteAsync_PreviousStructureFileMissing_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, previousStructure: StructureJson());
        File.Delete(i.PreviousStructure);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be($"File(s) not found: previousStructureFullFilename: {i.PreviousStructure}");
    });

    [Fact]
    public Task ExecuteAsync_InvalidPreviousStructureFile_FailsNamingThatFile() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, previousStructure: StructureJson(questionnaire: "gd"));

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.PreviousStructure})")
            .And.Contain("questionnaire must be 'rle' (found 'gd').");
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
