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

namespace ItrqTool.Tasks.Tests.RiskLevelQuestionValidationV01;

// Task-level tests for RiskLevelQuestionValidation_v01 and _v02 (one theory per behaviour, run for both
// tasks): parameter/input/file guards, the two structure files (current/template and previous), the
// task settings, the structure gate (headers taken from the structure files), a previous response read
// with its own geometry, a wiring smoke over a mocked reader, and cancellation. Workbook content comes
// from the mocked IExcelStructureReader; the files only need to exist.
public sealed class RiskLevelQuestionValidationTaskTests
{
    private const string Sheet = "IT Risk Level Questions";

    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-rlq-task-tests", Guid.NewGuid().ToString("N"));

    private static string Col(string role, string letter, string headerSuffix = "") => $$"""
      "{{role}}":{"column":"{{letter}}","header":"{{role}} header{{headerSuffix}}"}
    """;

    // The production letters per version: v01 O/Q, v02 M (how), P/R.
    private static (string ProvidedBy, string XrefId) Letters(string version) =>
        version == "v01" ? ("O", "Q") : ("P", "R");

    // providedBy/xrefId letters, the xref header text and the section rows are parameters, so a test can
    // describe a previous year whose template differs in geometry from the current one.
    private static string StructureJson(
        string version, string? providedBy = null, string? xrefId = null, string headerSuffix = "",
        int sectionHeaderRow = 3, string questionnaire = "rlq", string extraColumns = "")
    {
        var (p, x) = Letters(version);
        var how = version == "v02" ? Col("howExplanation", "M") + "," : "";
        return $$"""
        {
          "questionnaire":"{{questionnaire}}","version":"{{version}}","formatVersion":1,"sheetName":"{{Sheet}}","headerRow":2,
          "columns":{
            {{Col("questionNumber","C")}},{{Col("text","D")}},{{Col("guidance","E")}},{{Col("requestedType","F")}},
            {{Col("previousAnswer","G")}},{{Col("answer","H")}},{{Col("requestedExplanation","I")}},
            {{Col("previousExplanation","J")}},{{Col("currentExplanation","K")}},{{Col("materialChange","L")}},
            {{how}}{{extraColumns}}{{Col("providedBy",providedBy ?? p)}},{{Col("xrefId",xrefId ?? x,headerSuffix)}}
          },
          "sections":[{"headerRow":{{sectionHeaderRow}},"firstDataRow":{{sectionHeaderRow + 1}},"lastDataRow":{{sectionHeaderRow + 6}},"expectedName":"IT security risk"}]
        }
        """;
    }

    // One section header row and one question row right below it.
    private static IReadOnlyList<ExcelRowStructure> Rows(
        string version, string answer = "5", string? providedBy = null, string? xrefId = null,
        int sectionHeaderRow = 3, string xref = "R-SEC-01", string materialChange = "No")
    {
        var (p, x) = Letters(version);
        return
        [
            new ExcelRowStructure(sectionHeaderRow, new Dictionary<string, ExcelCellStructure> { ["D"] = new("IT security risk", null, null, null) }),
            new ExcelRowStructure(sectionHeaderRow + 1, new Dictionary<string, ExcelCellStructure>
            {
                ["C"] = new("1", null, null, null),
                ["D"] = new("Number of incidents?", null, null, null),
                ["F"] = new("Count", null, null, null),   // requested type → findings' RequestedData
                ["H"] = new(answer, null, null, null),
                ["L"] = new(materialChange, null, null, null),
                [providedBy ?? p] = new("Unit-A", null, null, null),
                [xrefId ?? x] = new(xref, null, null, null),
            }),
        ];
    }

    private sealed record Inputs(
        string Current, string Template, string Previous, string Structure, string PreviousStructure);

    // Without previousStructure, both parameters name the same file (the single-structure behaviour).
    private static Inputs WriteInputs(string dir, string version, string? structure = null, string? previousStructure = null)
    {
        var structurePath = Path.Combine(dir, $"rlq-{version}.json");
        var inputs = new Inputs(
            Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"),
            structurePath,
            previousStructure is null ? structurePath : Path.Combine(dir, $"rlq-{version}-previous.json"));
        foreach (var path in new[] { inputs.Current, inputs.Template, inputs.Previous })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add(Sheet); wb.SaveAs(path); }
        File.WriteAllText(inputs.Structure, structure ?? StructureJson(version));
        if (previousStructure is not null) File.WriteAllText(inputs.PreviousStructure, previousStructure);
        return inputs;
    }

    // previousAnswer is the previous response's H value as the DV read sees it (the deviation check
    // compares native values), so it must match the answer in previousRows.
    private static IExcelStructureReader Reader(
        string version, string? previousPath = null, IReadOnlyList<ExcelRowStructure>? previousRows = null,
        double previousAnswer = 5)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(Arg.Any<string>(), Sheet).Returns(Rows(version));
        if (previousPath is not null && previousRows is not null)
            reader.ReadRows(previousPath, Sheet).Returns(previousRows);
        reader.ReadCells(Arg.Any<string>(), Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(Dv(5));
        if (previousPath is not null)
            reader.ReadCells(previousPath, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(Dv(previousAnswer));
        return reader;
    }

    // The answer (H) and material-change (L) DV cells of rows 4 and 5.
    private static Dictionary<string, ExcelCellStructure> Dv(double answer)
    {
        var dv = new Dictionary<string, ExcelCellStructure>();
        foreach (var row in new[] { 4, 5 })
        {
            dv[$"H{row}"] = new(answer.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "WholeNumber", "0", null, "EqualOrGreaterThan", NativeValue: answer);
            dv[$"L{row}"] = new("No", "List", "\"No,Yes\"", null);
        }
        return dv;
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

    private static IWorkflowTask MakeTask(
        string version, IExcelStructureReader reader, IEnumerable<ISchemaVerificationStrategy>? strategies = null)
    {
        strategies ??= [new CapturingStrategy()];
        return version == "v01"
            ? new RiskLevelQuestionValidationV01Task(reader, strategies, NullLogger<RiskLevelQuestionValidationV01Task>.Instance)
            : new RiskLevelQuestionValidationV02Task(reader, strategies, NullLogger<RiskLevelQuestionValidationV02Task>.Instance);
    }

    private static Dictionary<string, string> DefaultSettings(string version) =>
        version == "v01"
            ? new() { ["deviationThreshold"] = "0.25" }
            : new() { ["deviationThreshold"] = "0.25", ["materialChangeExplanationTriggers"] = "Yes" };

    private static TaskExecutionContext Ctx(
        string dir, string version, Inputs i, out string reportPath, Dictionary<string, string>? settings = null,
        bool withStructure = true, bool withPreviousStructure = true)
    {
        reportPath = Path.Combine(dir, "report.json");
        var parameters = new Dictionary<string, string>(settings ?? DefaultSettings(version), StringComparer.OrdinalIgnoreCase);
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

    private static async Task<ValidationReport> Report(string reportPath) =>
        ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));

    [Theory]
    [InlineData("v01", "RiskLevelQuestionValidation_v01")]
    [InlineData("v02", "RiskLevelQuestionValidation_v02")]
    public void TaskType_IsCorrectString(string version, string expected)
    {
        MakeTask(version, Substitute.For<IExcelStructureReader>()).TaskType.Should().Be(expected);
    }

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_ConsistentInputs_WritesEmptyReport_Succeeds(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);

        var result = await MakeTask(version, Reader(version)).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        var report = await Report(reportPath);
        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be($"RiskLevelQuestionValidation_{version}");
        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    [Theory]
    [InlineData("v01", new[] { "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "O", "Q" })]
    [InlineData("v02", new[] { "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "P", "R" })]
    public Task ExecuteAsync_StructureGate_ChecksAllThreeFilesAgainstTheStructureFileHeaders(
        string version, string[] columns) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var strategy = new CapturingStrategy();

        await MakeTask(version, Reader(version), [strategy]).ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        strategy.Calls.Select(c => (c.FilePath, c.Schema.Questionnaire, c.Schema.QuestionnaireVersion))
            .Should().Equal((i.Current, "rlq", version), (i.Template, "rlq", version), (i.Previous, "rlq", version));
        strategy.Calls[0].Schema.Columns.Select(c => c.Column).Should().Equal(columns);
        strategy.Calls[0].Schema.Columns.Single(c => c.Column == Letters(version).XrefId)
            .CanonicalHeader.Should().Be("xrefId header");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_StructureGate_ChecksThePreviousResponseAgainstThePreviousStructureFile(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version, previousStructure: StructureJson(version, headerSuffix: " 2024"));
        var strategy = new CapturingStrategy();

        await MakeTask(version, Reader(version), [strategy]).ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        strategy.Calls.Select(c => c.FilePath).Should().Equal(i.Current, i.Template, i.Previous);
        string XrefHeader(int call) =>
            strategy.Calls[call].Schema.Columns.Single(c => c.Column == Letters(version).XrefId).CanonicalHeader;
        XrefHeader(0).Should().Be("xrefId header");
        XrefHeader(1).Should().Be("xrefId header");
        XrefHeader(2).Should().Be("xrefId header 2024");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_StructureParametersMissing_FailNamingBoth(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);

        var result = await MakeTask(version, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, version, i, out _, withStructure: false, withPreviousStructure: false), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Required parameter(s) missing or empty: currentStructureFullFilename, previousStructureFullFilename.");
    });

    // The legacy single config parameter gets no special case: the structure-file parameters are missing.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_LegacyConfigurationParameterOnly_FailsAsMissingStructureParameters(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var settings = new Dictionary<string, string> { ["configurationFullFilename"] = i.Structure };

        var result = await MakeTask(version, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, version, i, out _, settings: settings, withStructure: false, withPreviousStructure: false),
                CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Required parameter(s) missing or empty: currentStructureFullFilename, previousStructureFullFilename.");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_PreviousStructureFileMissing_FailsNamingIt(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version, previousStructure: StructureJson(version));
        File.Delete(i.PreviousStructure);

        var result = await MakeTask(version, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be($"File(s) not found: previousStructureFullFilename: {i.PreviousStructure}");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_InputWorkbookMissing_FailsNamingIt(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        File.Delete(i.Template);

        var result = await MakeTask(version, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be($"File(s) not found: emptyTemplate: {i.Template}");
    });

    [Theory]
    [InlineData("v01", "v02")]
    [InlineData("v02", "v01")]
    public Task ExecuteAsync_StructureFileOfAnotherVersion_FailsAsStructureError(string version, string other) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version, structure: StructureJson(other));

        var result = await MakeTask(version, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.Structure})")
            .And.Contain($"version must be '{version}' (found '{other}').");
    });

    // Both files load as the task's version, so they have the same column roles: a missing role is rejected.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_PreviousStructureMissingARole_FailsNamingTheRole(string version) => InTempDir(async dir =>
    {
        var previous = StructureJson(version).Replace(Col("guidance", "E") + ",", "");
        previous.Should().NotContain("\"guidance\"");
        var i = WriteInputs(dir, version, previousStructure: previous);

        var result = await MakeTask(version, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.PreviousStructure})")
            .And.Contain("columns.guidance is required.");
    });

    // RLQ-ED has no validation task: its structure file is refused by name.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_EdStructureFile_FailsNamingTheQuestionnaire(string version) => InTempDir(async dir =>
    {
        var ed = StructureJson(version, questionnaire: "rlq-ed",
            extraColumns: Col("previousAnswerHolding", "S") + "," + Col("previousAnswerEboe", "T") + "," +
                          Col("answerHolding", "U") + "," + Col("answerEboe", "V") + ",");
        var i = WriteInputs(dir, version, previousStructure: ed);

        var result = await MakeTask(version, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be($"Structure file error ({i.PreviousStructure}): Configuration is invalid: questionnaire must be 'rlq' (found 'rlq-ed').");
    });

    [Fact]
    public Task ExecuteAsync_V01_InvalidTaskParameters_FailWithOneMessageListingEveryProblem() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, "v01");
        var settings = new Dictionary<string, string> { ["materialChangeExplanationTriggers"] = "Yes" };

        var result = await MakeTask("v01", Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, "v01", i, out _, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Invalid task parameter(s): deviationThreshold is required. " +
            "materialChangeExplanationTriggers is not used by this task; remove it.");
    });

    [Fact]
    public Task ExecuteAsync_V02_TriggersMissing_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, "v02");
        var settings = new Dictionary<string, string> { ["deviationThreshold"] = "0.25" };

        var result = await MakeTask("v02", Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, "v02", i, out _, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Invalid task parameter(s): materialChangeExplanationTriggers is required.");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_UnknownSeverityOverrideId_Fails(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var settings = DefaultSettings(version);
        settings["severityOverrides"] = "no.such.finding=Warning";

        var result = await MakeTask(version, Reader(version))
            .ExecuteAsync(Ctx(dir, version, i, out _, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error &&
            m.Text == "Invalid task parameter(s): Unknown SeverityOverrides keys: no.such.finding");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_SeverityOverride_Applies(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var settings = DefaultSettings(version);
        settings["severityOverrides"] = "cross-year.answer-deviation=Warning";   // default is Information
        var reader = Reader(version, i.Previous, Rows(version, answer: "100"), previousAnswer: 100);

        var result = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Deviation && f.Evaluation == FindingEvaluation.Warning && f.CellAddresses == "H4");
    });

    // RequestedData: a question finding carries the question's requested type (F); the
    // requestedDataNotApplicable parameter does not touch it.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_QuestionFinding_RequestedData_IsTheRequestedType(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var settings = DefaultSettings(version);
        settings["requestedDataNotApplicable"] = "-";
        var reader = Reader(version, i.Previous, Rows(version, answer: "100"), previousAnswer: 100);

        var result = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        (await Report(reportPath)).Findings.Should().ContainSingle().Which.RequestedData.Should().Be("Count");
    });

    // deviationMinimumValue: 5 (current) vs 100 (previous) is reported by default; with a minimum of 1000 the
    // larger value (100) is below it, so the pair is not checked.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_DeviationMinimumValue_SkipsSmallNumbers(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var reader = Reader(version, i.Previous, Rows(version, answer: "100"), previousAnswer: 100);

        var withoutMinimum = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath1, settings: DefaultSettings(version)), CancellationToken.None);
        withoutMinimum.Succeeded.Should().BeTrue(string.Join("; ", withoutMinimum.Messages.Select(m => m.Text)));
        (await Report(reportPath1)).Findings.Should().ContainSingle(f => f.Check == ValidationCheck.Deviation);

        var settings = DefaultSettings(version);
        settings["deviationMinimumValue"] = "1000";
        var withMinimum = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath2, settings: settings), CancellationToken.None);
        withMinimum.Succeeded.Should().BeTrue(string.Join("; ", withMinimum.Messages.Select(m => m.Text)));
        (await Report(reportPath2)).Findings.Should().NotContain(f => f.Check == ValidationCheck.Deviation);
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_InvalidDeviationMinimumValue_Fails(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var settings = DefaultSettings(version);
        settings["deviationMinimumValue"] = "-1";

        var result = await MakeTask(version, Reader(version))
            .ExecuteAsync(Ctx(dir, version, i, out _, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error &&
            m.Text.Contains("deviationMinimumValue must be >= 0 (found -1)."));
    });

    // The previous year's template placed providedBy and xrefId elsewhere and moved the section one row
    // down. Read with its own structure file, its question matches the current one by XrefId, so the
    // cross-year deviation check runs on it.
    [Theory]
    [InlineData("v01", "S", "T")]
    [InlineData("v02", "S", "T")]
    public Task ExecuteAsync_PreviousWithOwnGeometry_IsReadWithItsStructureFile(
        string version, string providedBy, string xrefId) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version,
            previousStructure: StructureJson(version, providedBy: providedBy, xrefId: xrefId, sectionHeaderRow: 4));
        var reader = Reader(version, i.Previous,
            Rows(version, answer: "100", providedBy: providedBy, xrefId: xrefId, sectionHeaderRow: 4), previousAnswer: 100);

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        var report = await Report(reportPath);
        report.Halted.Should().BeNull();
        report.Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Deviation && f.CellAddresses == "H4");
    });

    // Control: the same previous workbook read with the CURRENT structure file. Its declared section
    // header row (3) is empty and its key sits in another column, so no previous question is read and
    // the cross-year deviation check silently has nothing to compare.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_PreviousWithOwnGeometry_ReadWithTheCurrentStructure_LosesTheCrossYearCheck(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var reader = Reader(version, i.Previous,
            Rows(version, answer: "100", providedBy: "S", xrefId: "T", sectionHeaderRow: 4), previousAnswer: 100);

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        (await Report(reportPath)).Findings.Should().NotContain(f => f.Check == ValidationCheck.Deviation,
            "no previous question was read, so the 5 vs 100 deviation is missed");
    });

    // A malformed (duplicated) key in the previous response is addressed at the previous file's XrefId column.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_MalformedKeyInPrevious_IsReportedAtThePreviousXrefColumn(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version,
            previousStructure: StructureJson(version, providedBy: "S", xrefId: "T", sectionHeaderRow: 4));
        // Two separate runs of the same key (rows 5 and 7, a different key in between) → Duplicate on both.
        IReadOnlyList<ExcelRowStructure> previousRows =
        [
            .. Rows(version, providedBy: "S", xrefId: "T", sectionHeaderRow: 4),
            new ExcelRowStructure(6, new Dictionary<string, ExcelCellStructure>
            {
                ["D"] = new("Other question?", null, null, null), ["H"] = new("1", null, null, null),
                ["L"] = new("No", null, null, null), ["T"] = new("R-SEC-02", null, null, null),
            }),
            new ExcelRowStructure(7, new Dictionary<string, ExcelCellStructure>
            {
                ["D"] = new("Number of incidents?", null, null, null), ["H"] = new("2", null, null, null),
                ["L"] = new("No", null, null, null), ["T"] = new("R-SEC-01", null, null, null),
            }),
        ];
        var reader = Reader(version, i.Previous, previousRows);

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        var report = await Report(reportPath);
        report.Halted.Should().BeTrue();
        report.Findings.Select(f => f.CellAddresses).Should().Equal("T5", "T7");
        report.Findings.Should().OnlyContain(f =>
            f.Check == ValidationCheck.Structure && f.CheckResult.Contains("the previous response"));
        report.Findings.Should().OnlyContain(f => f.RequestedData == "N/A", "a malformed key is not about one question");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_NoVerificationStrategy_FailsAsSchemaAssetError(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);

        var result = await MakeTask(version, Reader(version), []).ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error &&
            m.Text == $"Worksheet-structure schema asset error: Unsupported schemaFormatVersion 1 for rlq-{version}.");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_AlreadyCancelledToken_Throws(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () => await MakeTask(version, Reader(version)).ExecuteAsync(Ctx(dir, version, i, out _), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    });

    // ── allowedEmptyAnswersFullFilename (AllowedEmptyAnswerList) ────────────────

    private static string AllowedEmptyJson(string version, string questionnaire, params string[] answers)
    {
        var entries = string.Join(", ", answers.Select(a => "{ \"answer\": \"" + a + "\" }"));
        return $$"""
            { "questionnaire": "{{questionnaire}}", "version": "{{version}}", "allowedEmptyAnswers": [ {{entries}} ] }
            """;
    }

    private static Dictionary<string, string> WithAllowedEmpty(string version, string path)
    {
        var settings = DefaultSettings(version);
        settings["allowedEmptyAnswersFullFilename"] = path;
        return settings;
    }

    // The current response leaves H and L of R-SEC-01 blank: reported without the list, silent with it.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_AllowedEmpty_ListedQuestion_BlankAnswerAndMaterialChange_AreNotReported(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "allowed-empty.json");
        File.WriteAllText(listPath, AllowedEmptyJson(version, "rlq", "R-SEC-01"));
        var reader = Reader(version);
        reader.ReadRows(i.Current, Sheet).Returns(Rows(version, answer: "", materialChange: ""));

        var without = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath1), CancellationToken.None);
        without.Succeeded.Should().BeTrue(string.Join("; ", without.Messages.Select(m => m.Text)));
        (await Report(reportPath1)).Findings.Where(f => f.Check == ValidationCheck.MissingResponse)
            .Select(f => f.CellAddresses).Should().BeEquivalentTo("H4", "L4");

        var with = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath2, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);
        with.Succeeded.Should().BeTrue(string.Join("; ", with.Messages.Select(m => m.Text)));
        (await Report(reportPath2)).Findings.Should().NotContain(f => f.Check == ValidationCheck.MissingResponse);
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_AllowedEmpty_FileMissing_Fails(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "missing.json");

        var result = await MakeTask(version, Reader(version))
            .ExecuteAsync(Ctx(dir, version, i, out _, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be($"File(s) not found: allowedEmptyAnswersFullFilename: {listPath}");
    });

    // The list mirrors the current structure file: a GD list (or another version) is refused.
    [Theory]
    [InlineData("v01", "gd", "v01", "questionnaire must be 'rlq'")]
    [InlineData("v02", "rlq", "v01", "version must be 'v02'")]
    public Task ExecuteAsync_AllowedEmpty_WrongQuestionnaireOrVersion_Fails(
        string version, string listQuestionnaire, string listVersion, string expected) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "allowed-empty.json");
        File.WriteAllText(listPath, AllowedEmptyJson(listVersion, listQuestionnaire, "R-SEC-01"));

        var result = await MakeTask(version, Reader(version))
            .ExecuteAsync(Ctx(dir, version, i, out _, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Allowed-empty answers file error ({listPath}): ").And.Contain(expected);
    });

    // A key the template does not have fails the task; RLQ keys are bare XrefIds, so qid:answerId never matches.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_AllowedEmpty_KeyNotInTemplate_FailsNamingIt(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "allowed-empty.json");
        File.WriteAllText(listPath, AllowedEmptyJson(version, "rlq", "R-SEC-01", "R-SEC-99", "R-SEC-01:A-01"));

        var result = await MakeTask(version, Reader(version))
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error &&
            m.Text == $"Allowed-empty answers file error ({listPath}): not in the empty template: R-SEC-99, R-SEC-01:A-01.");
        File.Exists(reportPath).Should().BeFalse();
    });

    // A template with a blank key can't be trusted: the template check is skipped and the gate reports the key.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_AllowedEmpty_MalformedTemplateKey_SkipsTheTemplateCheck(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "allowed-empty.json");
        File.WriteAllText(listPath, AllowedEmptyJson(version, "rlq", "R-SEC-99"));
        var reader = Reader(version);
        reader.ReadRows(i.Template, Sheet).Returns(Rows(version, xref: ""));

        var result = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        var report = await Report(reportPath);
        report.Halted.Should().BeTrue();
        report.Findings.Should().OnlyContain(f => f.Check == ValidationCheck.Structure && f.Evaluation == FindingEvaluation.Fatal);
    });
}
