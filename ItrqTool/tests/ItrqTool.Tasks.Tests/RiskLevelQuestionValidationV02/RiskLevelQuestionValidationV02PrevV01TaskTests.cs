using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.Tests.RiskLevelQuestionValidationV02;

// Task-level tests for RiskLevelQuestionValidation_v02_prev_v01: parameter/input/file guards, the versions of
// the two structure files, the structure gate, the v01 previous read with its own columns, the task settings,
// the allowed-empty list and cancellation. Workbook content comes from the mocked IExcelStructureReader; the
// files only need to exist.
public sealed class RiskLevelQuestionValidationV02PrevV01TaskTests
{
    private const string Sheet = "IT Risk Level Questions";

    private static string Col(string role, string letter) =>
        $$""" "{{role}}":{"column":"{{letter}}","header":"{{role}} header"} """;

    // The production letters: v01 providedBy O / xrefId Q; v02 howExplanation M, providedBy P / xrefId R.
    private static string StructureJson(string version, string questionnaire = "rlq", string extraColumns = "")
    {
        var tail = version == "v01"
            ? $"{Col("providedBy", "O")},{Col("xrefId", "Q")}"
            : $"{Col("howExplanation", "M")},{Col("providedBy", "P")},{Col("xrefId", "R")}";
        return $$"""
        {
          "questionnaire":"{{questionnaire}}","version":"{{version}}","formatVersion":1,"sheetName":"{{Sheet}}","headerRow":2,
          "columns":{
            {{Col("questionNumber", "C")}},{{Col("text", "D")}},{{Col("guidance", "E")}},{{Col("requestedType", "F")}},
            {{Col("previousAnswer", "G")}},{{Col("answer", "H")}},{{Col("requestedExplanation", "I")}},
            {{Col("previousExplanation", "J")}},{{Col("currentExplanation", "K")}},{{Col("materialChange", "L")}},
            {{extraColumns}}{{tail}}
          },
          "sections":[{"headerRow":3,"firstDataRow":4,"lastDataRow":9,"expectedName":"IT security risk"}]
        }
        """;
    }

    private static ExcelCellStructure Cell(string text) => new(text, null, null, null);

    private static IReadOnlyList<ExcelRowStructure> Rows(
        string version, string answer = "5", string xref = "R-SEC-01", string materialChange = "No",
        string text = "Number of incidents?") =>
    [
        new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure> { ["D"] = Cell("IT security risk") }),
        new ExcelRowStructure(4, new Dictionary<string, ExcelCellStructure>
        {
            ["C"] = Cell("1"), ["D"] = Cell(text), ["F"] = Cell("Count"), ["H"] = Cell(answer), ["L"] = Cell(materialChange),
            [version == "v01" ? "O" : "P"] = Cell("Unit-A"),
            [version == "v01" ? "Q" : "R"] = Cell(xref),
        }),
    ];

    private static Dictionary<string, ExcelCellStructure> Dv(double answer) => new()
    {
        ["H4"] = new(answer.ToString(CultureInfo.InvariantCulture), "WholeNumber", "0", null, "EqualOrGreaterThan", NativeValue: answer),
        ["L4"] = new("No", "List", "\"No,Yes\"", null),
    };

    private sealed class Scenario
    {
        public required string Dir { get; init; }
        public string Current           => Path.Combine(Dir, "current.xlsx");
        public string Template          => Path.Combine(Dir, "template.xlsx");
        public string Previous          => Path.Combine(Dir, "previous.xlsx");
        public string Structure         => Path.Combine(Dir, "rlq-v02.json");
        public string PreviousStructure => Path.Combine(Dir, "rlq-v01.json");
        public string AllowedEmpty      => Path.Combine(Dir, "allowed-empty.json");
        public string ReportPath        => Path.Combine(Dir, "report.json");
        public Dictionary<string, string> Parameters { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IExcelStructureReader Reader { get; } = Substitute.For<IExcelStructureReader>();
        public CapturingStrategy Strategy { get; } = new();

        public void SetPrevious(double answer, string xref = "R-SEC-01", string text = "Number of incidents?")
        {
            Reader.ReadRows(Previous, Sheet).Returns(Rows("v01", answer.ToString(CultureInfo.InvariantCulture), xref, text: text));
            Reader.ReadCells(Previous, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(Dv(answer));
        }

        public Task<TaskResult> Run(CancellationToken ct = default, bool withStrategy = true) =>
            new RiskLevelQuestionValidationV02PrevV01Task(
                    Reader, withStrategy ? [Strategy] : [], NullLogger<RiskLevelQuestionValidationV02PrevV01Task>.Instance)
                .ExecuteAsync(new TaskExecutionContext(
                    "validate",
                    new Dictionary<string, string>
                    {
                        ["currentResponse"] = Current, ["emptyTemplate"] = Template, ["previousResponse"] = Previous,
                    },
                    new Dictionary<string, string> { ["report"] = ReportPath }, NullLogger.Instance, Dir)
                { Parameters = Parameters }, ct);

        public async Task<ValidationReport> RunToReport()
        {
            var result = await Run();
            result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
            return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(ReportPath));
        }

        public async Task<string> RunToSingleError()
        {
            var result = await Run();
            result.Succeeded.Should().BeFalse();
            File.Exists(ReportPath).Should().BeFalse();
            return result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error).Which.Text;
        }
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

    // A consistent trio: one question, answered 5 in both years.
    private static async Task InScenario(Func<Scenario, Task> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-rlqv02prevv01-task-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var s = new Scenario { Dir = dir };
            foreach (var path in new[] { s.Current, s.Template, s.Previous })
                File.WriteAllText(path, "");
            File.WriteAllText(s.Structure, StructureJson("v02"));
            File.WriteAllText(s.PreviousStructure, StructureJson("v01"));
            s.Parameters["currentStructureFullFilename"]      = s.Structure;
            s.Parameters["previousStructureFullFilename"]     = s.PreviousStructure;
            s.Parameters["deviationThreshold"]                = "0.25";
            s.Parameters["materialChangeExplanationTriggers"] = "Yes";
            s.Reader.ReadRows(Arg.Any<string>(), Sheet).Returns(Rows("v02"));
            s.Reader.ReadCells(Arg.Any<string>(), Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(Dv(5));
            s.SetPrevious(5);
            await body(s);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public Task ConsistentInputs_WriteEmptyReport() => InScenario(async s =>
    {
        var report = await s.RunToReport();

        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be("RiskLevelQuestionValidation_v02_prev_v01");
        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    [Fact]
    public Task StructureGate_ChecksEachWorkbookAgainstItsOwnVersion() => InScenario(async s =>
    {
        await s.RunToReport();

        s.Strategy.Calls.Select(c => (c.FilePath, c.Schema.Questionnaire, c.Schema.QuestionnaireVersion))
            .Should().Equal((s.Current, "rlq", "v02"), (s.Template, "rlq", "v02"), (s.Previous, "rlq", "v01"));
        s.Strategy.Calls[2].Schema.Columns.Select(c => c.Column)
            .Should().Equal("C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "O", "Q");
    });

    [Theory]
    [InlineData("Number of incidents?")]
    [InlineData("A completely different wording")]   // matched by XrefId only
    public Task PreviousAnswerDiffers_IsReportedAsDeviation(string previousText) => InScenario(async s =>
    {
        s.SetPrevious(100, text: previousText);

        (await s.RunToReport()).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Deviation && f.Evaluation == FindingEvaluation.Information
            && f.CellAddresses == "H4" && f.RequestedData == "Count" && f.ProvidedBy == "Unit-A");
    });

    [Fact]
    public Task XrefIdNotInPreviousYear_NoCrossYearFinding() => InScenario(async s =>
    {
        s.SetPrevious(100, xref: "R-SEC-77");

        (await s.RunToReport()).Findings.Should().BeEmpty();
    });

    [Fact]
    public Task DeviationMinimumValue_And_SeverityOverride_Apply() => InScenario(async s =>
    {
        s.SetPrevious(100);
        s.Parameters["severityOverrides"] = "cross-year.answer-deviation=Warning";
        (await s.RunToReport()).Findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Warning);

        s.Parameters["deviationMinimumValue"] = "1000";
        (await s.RunToReport()).Findings.Should().BeEmpty();
    });

    [Fact]
    public Task BlankKeyInPrevious_HaltsAndIsReportedAtTheV01XrefColumn() => InScenario(async s =>
    {
        s.SetPrevious(5, xref: "");

        var report = await s.RunToReport();

        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.CellAddresses == "Q4" && f.Evaluation == FindingEvaluation.Fatal && f.RequestedData == "N/A"
            && f.CheckResult.Contains("the previous response"));
    });

    [Fact]
    public Task StructureParametersMissing_FailNamingBoth() => InScenario(async s =>
    {
        s.Parameters.Remove("currentStructureFullFilename");
        s.Parameters.Remove("previousStructureFullFilename");

        (await s.RunToSingleError()).Should()
            .Be("Required parameter(s) missing or empty: currentStructureFullFilename, previousStructureFullFilename.");
    });

    [Fact]
    public Task TriggersMissing_Fails() => InScenario(async s =>
    {
        s.Parameters.Remove("materialChangeExplanationTriggers");

        (await s.RunToSingleError()).Should()
            .Be("Invalid task parameter(s): materialChangeExplanationTriggers is required.");
    });

    [Fact]
    public Task UnknownSeverityOverrideId_Fails() => InScenario(async s =>
    {
        s.Parameters["severityOverrides"] = "no.such.finding=Warning";

        (await s.RunToSingleError()).Should()
            .Be("Invalid task parameter(s): Unknown SeverityOverrides keys: no.such.finding");
    });

    [Fact]
    public Task FilesMissing_FailNamingThem() => InScenario(async s =>
    {
        File.Delete(s.PreviousStructure);
        File.Delete(s.Previous);

        (await s.RunToSingleError()).Should()
            .Be($"File(s) not found: previousStructureFullFilename: {s.PreviousStructure}; previousResponse: {s.Previous}");
    });

    [Fact]
    public Task CurrentStructureOfV01_Fails() => InScenario(async s =>
    {
        File.WriteAllText(s.Structure, StructureJson("v01"));

        (await s.RunToSingleError()).Should().StartWith($"Structure file error ({s.Structure})")
            .And.Contain("version must be 'v02' (found 'v01').");
    });

    [Fact]
    public Task PreviousStructureOfV02_Fails() => InScenario(async s =>
    {
        File.WriteAllText(s.PreviousStructure, StructureJson("v02"));

        (await s.RunToSingleError()).Should().StartWith($"Structure file error ({s.PreviousStructure})")
            .And.Contain("version must be 'v01' (found 'v02').");
    });

    [Fact]
    public Task EdStructureFile_FailsNamingTheQuestionnaire() => InScenario(async s =>
    {
        var edColumns = $"{Col("previousAnswerHolding", "S")},{Col("previousAnswerEboe", "T")}," +
                        $"{Col("answerHolding", "U")},{Col("answerEboe", "V")},";
        File.WriteAllText(s.PreviousStructure, StructureJson("v01", "rlq-ed", edColumns));

        (await s.RunToSingleError()).Should().Contain("questionnaire must be 'rlq' (found 'rlq-ed').");
    });

    [Fact]
    public Task NoVerificationStrategy_FailsAsSchemaAssetError() => InScenario(async s =>
    {
        var result = await s.Run(withStrategy: false);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Text.StartsWith("Worksheet-structure schema asset error:"));
    });

    [Fact]
    public Task MissingSheet_Fails() => InScenario(async s =>
    {
        s.Reader.ReadRows(s.Previous, Sheet).Returns(_ => throw new ArgumentException("no such sheet"));

        (await s.RunToSingleError()).Should().Be("no such sheet");
    });

    [Fact]
    public Task AlreadyCancelledToken_Throws() => InScenario(async s =>
    {
        var act = () => s.Run(new CancellationToken(canceled: true));

        await act.Should().ThrowAsync<OperationCanceledException>();
    });

    // ── allowedEmptyAnswersFullFilename: mirrors the CURRENT (v02) structure file ──

    private static void WriteAllowedEmpty(Scenario s, string version, string answer)
    {
        File.WriteAllText(s.AllowedEmpty, $$"""
            { "questionnaire": "rlq", "version": "{{version}}", "allowedEmptyAnswers": [ { "answer": "{{answer}}" } ] }
            """);
        s.Parameters["allowedEmptyAnswersFullFilename"] = s.AllowedEmpty;
    }

    [Fact]
    public Task AllowedEmpty_ListedQuestion_BlankAnswerAndMaterialChange_AreNotReported() => InScenario(async s =>
    {
        s.Reader.ReadRows(s.Current, Sheet).Returns(Rows("v02", answer: "", materialChange: ""));
        (await s.RunToReport()).Findings.Where(f => f.Check == ValidationCheck.MissingResponse)
            .Select(f => f.CellAddresses).Should().BeEquivalentTo("H4", "L4");

        WriteAllowedEmpty(s, "v02", "R-SEC-01");
        (await s.RunToReport()).Findings.Should().NotContain(f => f.Check == ValidationCheck.MissingResponse);
    });

    [Theory]
    [InlineData("v01", "R-SEC-01", "version must be 'v02'")]
    [InlineData("v02", "R-SEC-99", "not in the empty template: R-SEC-99.")]
    public Task AllowedEmpty_WrongVersionOrUnknownQuestion_Fails(string version, string answer, string expected) => InScenario(async s =>
    {
        WriteAllowedEmpty(s, version, answer);

        (await s.RunToSingleError()).Should()
            .StartWith($"Allowed-empty answers file error ({s.AllowedEmpty}): ").And.Contain(expected);
    });
}
