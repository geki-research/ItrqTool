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

// Task-level tests for GeneralDataValidation_v01: parameter/input/file guards, the two structure files
// (current/template and previous), the task settings, the structure gate (headers taken from the
// structure files), a previous response read with its own geometry, a wiring smoke over a mocked
// reader, and cancellation. Workbook content comes from the mocked IExcelStructureReader; the
// files only need to exist.
public sealed class GeneralDataValidationV01TaskTests
{
    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv01-task-tests", Guid.NewGuid().ToString("N"));

    private static string Col(string role, string letter, string headerSuffix = "") => $$"""
      "{{role}}":{"column":"{{letter}}","header":"{{role}} header{{headerSuffix}}"}
    """;

    // providedBy/xrefId letters, the header text and the section rows are parameters, so a test can
    // describe a previous year whose v01 template differs in geometry from the current one.
    private static string StructureJson(
        string version = "v01", string extraColumn = "", string providedBy = "O", string xrefId = "Q",
        string headerSuffix = "", int sectionHeaderRow = 3) => $$"""
    {
      "questionnaire":"gd","version":"{{version}}","formatVersion":1,"sheetName":"General Data","headerRow":2,
      "columns":{
        {{Col("questionNumber","C")}},{{Col("text","D")}},{{Col("guidance","E")}},{{Col("requestedType","F")}},
        {{Col("previousAnswer","G")}},{{Col("answer","H")}},{{Col("requestedExplanation","I")}},
        {{Col("previousExplanation","J")}},{{Col("currentExplanation","K")}},{{Col("materialChange","L")}},
        {{extraColumn}}{{Col("providedBy",providedBy)}},{{Col("xrefId",xrefId,headerSuffix)}}
      },
      "sections":[{"headerRow":{{sectionHeaderRow}},"firstDataRow":{{sectionHeaderRow + 1}},"lastDataRow":{{sectionHeaderRow + 6}},"expectedName":"G-ST","materialChangeRequired":true}]
    }
    """;

    // One section header row and one answer row right below it.
    private static IReadOnlyList<ExcelRowStructure> Rows(
        string answer = "5", string providedBy = "O", string xrefId = "Q", int sectionHeaderRow = 3,
        string xref = "G-ST-01:A-01") =>
    [
        new ExcelRowStructure(sectionHeaderRow, new Dictionary<string, ExcelCellStructure> { ["D"] = new("G-ST", null, null, null) }),
        new ExcelRowStructure(sectionHeaderRow + 1, new Dictionary<string, ExcelCellStructure>
        {
            ["C"] = new("1", null, null, null),
            ["D"] = new("Headcount?", null, null, null),
            ["F"] = new("FTEs", null, null, null),   // requested type → findings' RequestedData
            ["H"] = new(answer, null, null, null),
            ["L"] = new("No", null, null, null),
            [providedBy] = new("Unit-A", null, null, null),
            [xrefId] = new(xref, null, null, null),
        }),
    ];

    private sealed record Inputs(
        string Current, string Template, string Previous, string Structure, string PreviousStructure);

    // Without previousStructure, both parameters name the same file (the single-structure behaviour).
    private static Inputs WriteInputs(string dir, string? structure = null, string? previousStructure = null)
    {
        var structurePath = Path.Combine(dir, "gd-v01.json");
        var inputs = new Inputs(
            Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"),
            structurePath,
            previousStructure is null ? structurePath : Path.Combine(dir, "gd-v01-previous.json"));
        foreach (var path in new[] { inputs.Current, inputs.Template, inputs.Previous })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("General Data"); wb.SaveAs(path); }
        File.WriteAllText(inputs.Structure, structure ?? StructureJson());
        if (previousStructure is not null) File.WriteAllText(inputs.PreviousStructure, previousStructure);
        return inputs;
    }

    private static IExcelStructureReader Reader(
        string? currentPath = null, string currentAnswer = "5",
        string? previousPath = null, IReadOnlyList<ExcelRowStructure>? previousRows = null)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(Arg.Any<string>(), "General Data").Returns(Rows());
        if (currentPath is not null)
            reader.ReadRows(currentPath, "General Data").Returns(Rows(currentAnswer));
        if (previousPath is not null && previousRows is not null)
            reader.ReadRows(previousPath, "General Data").Returns(previousRows);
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
        string dir, Inputs i, out string reportPath, bool withStructure = true, Dictionary<string, string>? settings = null,
        bool withPreviousStructure = true)
    {
        reportPath = Path.Combine(dir, "report.json");
        var parameters = new Dictionary<string, string>(
            settings ?? new Dictionary<string, string> { ["deviationThreshold"] = "0.25" },
            StringComparer.OrdinalIgnoreCase);
        if (withStructure) parameters["currentStructureFullFilename"] = i.Structure;
        if (withPreviousStructure) parameters["previousStructureFullFilename"] = i.PreviousStructure;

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
    public Task ExecuteAsync_PreviousStructureParameterMissing_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _, withPreviousStructure: false), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Required parameter(s) missing or empty: previousStructureFullFilename.");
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
        var i = WriteInputs(dir, previousStructure: StructureJson(version: "v02",
            extraColumn: """ "howExplanation":{"column":"M","header":""}, """));

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.PreviousStructure})")
            .And.Contain("columns.howExplanation is not part of GD v01.");
    });

    // Loading as v01 guarantees both files have the same column roles: a missing role is rejected.
    [Fact]
    public Task ExecuteAsync_PreviousStructureMissingARole_FailsNamingTheRole() => InTempDir(async dir =>
    {
        var previous = StructureJson().Replace(Col("guidance", "E") + ",", "");
        previous.Should().NotContain("\"guidance\"");
        var i = WriteInputs(dir, previousStructure: previous);

        var result = await MakeTask(Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.PreviousStructure})")
            .And.Contain("columns.guidance is required.");
    });

    [Fact]
    public Task ExecuteAsync_StructureGate_ChecksThePreviousResponseAgainstThePreviousStructureFile() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, previousStructure: StructureJson(headerSuffix: " 2024"));
        var strategy = new CapturingStrategy();

        await MakeTask(Reader(), [strategy]).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        strategy.Calls.Select(c => c.FilePath).Should().Equal(i.Current, i.Template, i.Previous);
        string XrefHeader(int call) =>
            strategy.Calls[call].Schema.Columns.Single(c => c.Column == "Q").CanonicalHeader;
        XrefHeader(0).Should().Be("xrefId header");
        XrefHeader(1).Should().Be("xrefId header");
        XrefHeader(2).Should().Be("xrefId header 2024");
    });

    // The previous year's v01 template placed providedBy in P and xrefId in R and moved the section one
    // row down. Read with its own structure file, its answer matches the current one by qid, so the
    // cross-year deviation check runs on it.
    [Fact]
    public Task ExecuteAsync_PreviousWithOwnGeometry_IsReadWithItsStructureFile() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir,
            previousStructure: StructureJson(providedBy: "P", xrefId: "R", sectionHeaderRow: 4));
        var reader = Reader(previousPath: i.Previous,
            previousRows: Rows(answer: "100", providedBy: "P", xrefId: "R", sectionHeaderRow: 4));

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Halted.Should().BeNull();
        report.Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Deviation && f.CellAddresses == "H4");
    });

    // Control: the same previous workbook read with the CURRENT structure file. Its declared section
    // header row (3) is empty, so the parser never enters the section, reads no previous question and
    // the cross-year deviation check silently has nothing to compare — the flaw the separate previous
    // structure file removes. (An empty declared header row is not reported today.)
    [Fact]
    public Task ExecuteAsync_PreviousWithOwnGeometry_ReadWithTheCurrentStructure_LosesTheCrossYearCheck() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(previousPath: i.Previous,
            previousRows: Rows(answer: "100", providedBy: "P", xrefId: "R", sectionHeaderRow: 4));

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Halted.Should().BeNull();
        report.Findings.Should().BeEmpty("no previous question was read, so the 5 vs 100 deviation is missed");
    });

    // A malformed (blank) key in the previous response is addressed at the previous file's XrefId column.
    [Fact]
    public Task ExecuteAsync_MalformedKeyInPrevious_IsReportedAtThePreviousXrefColumn() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir,
            previousStructure: StructureJson(providedBy: "P", xrefId: "R", sectionHeaderRow: 4));
        var reader = Reader(previousPath: i.Previous,
            previousRows: Rows(providedBy: "P", xrefId: "R", sectionHeaderRow: 4, xref: "G-ST-01:A-01:X:Y"));

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Structure && f.CellAddresses == "R5" &&
            f.CheckResult.Contains("the previous response") && f.RequestedData == "N/A");
    });

    // deviationMinimumValue: 100 (current) vs 5 (previous) is reported by default; with a minimum of 1000 the
    // larger value (100) is below it, so the pair is not checked.
    [Fact]
    public Task ExecuteAsync_DeviationMinimumValue_SkipsSmallNumbers() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i.Current, currentAnswer: "100");
        // The default stub gives every workbook H4 = 5 (native); the current response holds 100.
        reader.ReadCells(i.Current, "General Data", Arg.Any<IReadOnlyList<string>>())
            .Returns(new Dictionary<string, ExcelCellStructure>
            {
                ["H4"] = new("100", "WholeNumber", "0", null, "EqualOrGreaterThan", NativeValue: 100.0),
                ["L4"] = new("No", "List", "\"No,Yes\"", null),
            });

        var withoutMinimum = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath1), CancellationToken.None);
        withoutMinimum.Succeeded.Should().BeTrue(string.Join("; ", withoutMinimum.Messages.Select(m => m.Text)));
        ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath1))
            .Findings.Should().ContainSingle(f => f.Check == ValidationCheck.Deviation);

        var settings = new Dictionary<string, string> { ["deviationThreshold"] = "0.25", ["deviationMinimumValue"] = "1000" };
        var withMinimum = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath2, settings: settings), CancellationToken.None);
        withMinimum.Succeeded.Should().BeTrue(string.Join("; ", withMinimum.Messages.Select(m => m.Text)));
        ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath2))
            .Findings.Should().NotContain(f => f.Check == ValidationCheck.Deviation);
    });

    // RequestedData: an answer finding carries the answer's requested type (F); a finding not about one
    // question (here the section-header gate) carries the requestedDataNotApplicable text.
    [Fact]
    public Task ExecuteAsync_AnswerFinding_RequestedData_IsTheAnswersRequestedType() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var settings = new Dictionary<string, string> { ["deviationThreshold"] = "0.25", ["requestedDataNotApplicable"] = "-" };

        var result = await MakeTask(Reader(i.Current, currentAnswer: ""))
            .ExecuteAsync(Ctx(dir, i, out var reportPath, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().ContainSingle(f => f.CellAddresses == "H4").Which.RequestedData.Should().Be("FTEs");
    });

    [Fact]
    public Task ExecuteAsync_SectionHeaderMismatch_RequestedData_IsTheParameterText() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(previousPath: i.Previous, previousRows:
        [
            new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure> { ["D"] = new("G-XX", null, null, null) }),
            .. Rows().Skip(1),
        ]);
        var settings = new Dictionary<string, string> { ["deviationThreshold"] = "0.25", ["requestedDataNotApplicable"] = "-" };

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out var reportPath, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle().Which.RequestedData.Should().Be("-");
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
