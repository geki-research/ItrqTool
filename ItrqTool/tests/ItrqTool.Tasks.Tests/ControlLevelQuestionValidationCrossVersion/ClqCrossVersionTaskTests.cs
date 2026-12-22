using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;
using static ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01.ClqTaskTestSupport;

namespace ItrqTool.Tasks.Tests.ControlLevelQuestionValidationCrossVersion;

// Task-level tests for ControlLevelQuestionValidation_v02_prev_v01 and _v01_prev_v02 (one theory per behaviour,
// run for both; the argument is the CURRENT version): parameter/file guards, the versions of the two structure
// files, the structure gate, the previous response read with its own version's columns, XrefId-only matching, the
// allowed-empty list and cancellation. Workbook content comes from the mocked IExcelStructureReader.
public sealed class ClqCrossVersionTaskTests
{
    private static string Other(string version) => version == "v01" ? "v02" : "v01";

    private static IReadOnlyList<ExcelRowStructure> Rows(
        string version, string answer = "1", string previousAnswer = "1", string xref = "X-01",
        string text = "1.1) Question one", string stability = "Yes")
    {
        var (p, x) = Letters(version);
        ExcelCellStructure Cell(string value) => new(value, null, null, null);
        var question = new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = Cell(text), ["F"] = Cell(previousAnswer), ["H"] = Cell(answer),
            ["I"] = Cell("Strengths"), ["J"] = Cell("Weaknesses"), [p] = Cell("Unit-A"), [x] = Cell(xref),
        };
        if (version == "v02") question["K"] = Cell(stability);
        return
        [
            new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure> { ["D"] = Cell("Chapter 1") }),
            new ExcelRowStructure(4, new Dictionary<string, ExcelCellStructure> { ["D"] = Cell("Section 1") }),
            new ExcelRowStructure(5, question),
        ];
    }

    private sealed class Scenario(string version, string dir)
    {
        public Inputs Files { get; } =
            WriteInputs(dir, version, previousStructure: StructureJson(Other(version)));
        public string AllowedEmpty => Path.Combine(dir, "allowed-empty.json");
        public string ReportPath   => Path.Combine(dir, "report.json");
        public Dictionary<string, string> Settings { get; } = DefaultSettings(version);
        public IExcelStructureReader Reader { get; } = Substitute.For<IExcelStructureReader>();
        public CapturingStrategy Strategy { get; } = new();

        public void SetCurrent(IReadOnlyList<ExcelRowStructure> rows)  => Reader.ReadRows(Files.Current, Sheet).Returns(rows);
        public void SetPrevious(IReadOnlyList<ExcelRowStructure> rows) => Reader.ReadRows(Files.Previous, Sheet).Returns(rows);

        public Task<TaskResult> Run(CancellationToken ct = default, bool withStrategy = true, bool withStructures = true)
        {
            IEnumerable<ISchemaVerificationStrategy> strategies = withStrategy ? [Strategy] : [];
            IWorkflowTask task = version == "v02"
                ? new ControlLevelQuestionValidationV02PrevV01Task(
                    Reader, strategies, NullLogger<ControlLevelQuestionValidationV02PrevV01Task>.Instance)
                : new ControlLevelQuestionValidationV01PrevV02Task(
                    Reader, strategies, NullLogger<ControlLevelQuestionValidationV01PrevV02Task>.Instance);
            return task.ExecuteAsync(
                Ctx(dir, version, Files, out _, Settings, withStructures, withStructures), ct);
        }

        public async Task<ValidationReport> RunToReport()
        {
            var result = await Run();
            result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
            return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(ReportPath));
        }

        public async Task<string> RunToSingleError(bool withStructures = true)
        {
            var result = await Run(withStructures: withStructures);
            result.Succeeded.Should().BeFalse();
            File.Exists(ReportPath).Should().BeFalse();
            return result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error).Which.Text;
        }
    }

    // A consistent trio: one question, answered 1 in both years, each workbook in its own version's columns.
    private static Task InScenario(string version, Func<Scenario, Task> body) =>
        InTempDir("ItrqTool-clq-cross-version-tests", async dir =>
        {
            var s = new Scenario(version, dir);
            s.SetCurrent(Rows(version));
            s.Reader.ReadRows(s.Files.Template, Sheet).Returns(Rows(version));
            s.SetPrevious(Rows(Other(version)));
            s.Reader.ReadCells(Arg.Any<string>(), Sheet, Arg.Any<IReadOnlyList<string>>())
                .Returns(new Dictionary<string, ExcelCellStructure>());
            await body(s);
        });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ConsistentInputs_WriteEmptyReport(string version) => InScenario(version, async s =>
    {
        var report = await s.RunToReport();

        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be($"ControlLevelQuestionValidation_{version}_prev_{Other(version)}");
        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task StructureGate_ChecksEachWorkbookAgainstItsOwnVersion(string version) => InScenario(version, async s =>
    {
        await s.RunToReport();

        s.Strategy.Calls.Select(c => (c.FilePath, c.Schema.Questionnaire, c.Schema.QuestionnaireVersion)).Should().Equal(
            (s.Files.Current, "clq", version), (s.Files.Template, "clq", version), (s.Files.Previous, "clq", Other(version)));
        s.Strategy.Calls[2].Schema.Columns.Select(c => c.Column).Should()
            .Contain(Letters(Other(version)).XrefId).And.HaveCount(version == "v01" ? 10 : 9);
    });

    [Theory]
    [InlineData("v01", "1.1) Question one")]
    [InlineData("v02", "1.1) Question one")]
    [InlineData("v01", "7.3) A completely different wording")]   // matched by XrefId only
    [InlineData("v02", "7.3) A completely different wording")]
    public Task PreviousAnswerDiffers_IsReportedAsDeviation(string version, string previousText) => InScenario(version, async s =>
    {
        s.SetCurrent(Rows(version, previousAnswer: "4"));
        s.SetPrevious(Rows(Other(version), answer: "4", text: previousText));

        (await s.RunToReport()).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Deviation && f.Evaluation == FindingEvaluation.Information
            && f.CellAddresses == "H5" && f.ProvidedBy == "Unit-A" && f.CheckResult.Contains("4 → 1"));
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task InjectedPreviousAnswerDiffers_IsReported(string version) => InScenario(version, async s =>
    {
        s.SetCurrent(Rows(version, previousAnswer: "2"));

        (await s.RunToReport()).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.FrozenValue && f.Evaluation == FindingEvaluation.Information && f.CellAddresses == "F5");

        s.Settings["checkLastYearsAnswerColumn"] = "false";
        (await s.RunToReport()).Findings.Should().BeEmpty();
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task CheckLastYearsAnswerColumnMissing_Fails(string version) => InScenario(version, async s =>
    {
        s.Settings.Remove("checkLastYearsAnswerColumn");

        (await s.RunToSingleError()).Should().Be("Invalid task parameter(s): checkLastYearsAnswerColumn is required (true or false).");
    });

    // The wording is last year's, the id is not: no lookalike finding, and the message claims no text comparison.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task XrefIdNotInPreviousYear_HasNoBaseline(string version) => InScenario(version, async s =>
    {
        s.SetPrevious(Rows(Other(version), answer: "4", xref: "X-77"));

        (await s.RunToReport()).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Structure && f.Evaluation == FindingEvaluation.Information
            && f.CellAddresses == Letters(version).XrefId + "5"
            && f.CheckResult == "No previous-year question has the identity key 'X-01'; new question with no cross-year baseline.");
    });

    [Theory]
    [InlineData("v01", "O5")]
    [InlineData("v02", "N5")]
    public Task BlankKeyInPrevious_IsReportedAtThePreviousVersionsXrefColumn(string version, string address) => InScenario(version, async s =>
    {
        s.SetPrevious(Rows(Other(version), xref: ""));

        var report = await s.RunToReport();

        report.Halted.Should().BeNull();
        report.Findings.Should().HaveCount(2);
        report.Findings[0].Should().Match<ValidationFinding>(f =>
            f.CellAddresses == address && f.Evaluation == FindingEvaluation.Fatal && f.CheckResult.Contains("the previous response"));
        report.Findings[1].Evaluation.Should().Be(FindingEvaluation.Information);
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task SeverityOverrideAndRequestedDataText_Apply(string version) => InScenario(version, async s =>
    {
        s.SetPrevious(Rows(Other(version), xref: "X-77"));
        s.Settings["severityOverrides"] = "cross-year.no-previous-baseline=Warning; cross-year.xrefid-conflict=Fatal";
        s.Settings["requestedDataNotApplicable"] = "n/a here";

        (await s.RunToReport()).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Evaluation == FindingEvaluation.Warning && f.RequestedData == "n/a here");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task UnknownSeverityOverrideId_Fails(string version) => InScenario(version, async s =>
    {
        s.Settings["severityOverrides"] = "no.such.finding=Warning";

        (await s.RunToSingleError()).Should().Be("Invalid task parameter(s): Unknown SeverityOverrides keys: no.such.finding");
    });

    [Fact]
    public Task V02Current_StabilityAnswersAreRequired_AndTheStabilityColumnIsChecked() => InScenario("v02", async s =>
    {
        s.SetCurrent(Rows("v02", stability: "Maybe"));
        (await s.RunToReport()).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.CellAddresses == "K5" && f.Evaluation == FindingEvaluation.Fatal);

        File.Delete(s.ReportPath);
        s.Settings.Remove("allowedStabilityAnswers");
        (await s.RunToSingleError()).Should().Be("Invalid task parameter(s): allowedStabilityAnswers is required.");
    });

    [Fact]
    public Task V01Current_StabilityAnswersAreRejected_AndLastYearsRatingIsNotChecked() => InScenario("v01", async s =>
    {
        s.SetPrevious(Rows("v02", stability: "Maybe"));
        (await s.RunToReport()).Findings.Should().BeEmpty();

        File.Delete(s.ReportPath);
        s.Settings["allowedStabilityAnswers"] = "Yes;No";
        (await s.RunToSingleError()).Should()
            .Be("Invalid task parameter(s): allowedStabilityAnswers is not used by this task; remove it.");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task StructureParametersMissing_FailNamingBoth(string version) => InScenario(version, async s =>
        (await s.RunToSingleError(withStructures: false)).Should()
            .Be("Required parameter(s) missing or empty: currentStructureFullFilename, previousStructureFullFilename."));

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task FilesMissing_FailNamingThem(string version) => InScenario(version, async s =>
    {
        File.Delete(s.Files.PreviousStructure);
        File.Delete(s.Files.Previous);

        (await s.RunToSingleError()).Should().Be(
            $"File(s) not found: previousStructureFullFilename: {s.Files.PreviousStructure}; previousResponse: {s.Files.Previous}");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task CurrentStructureOfTheOtherVersion_Fails(string version) => InScenario(version, async s =>
    {
        File.WriteAllText(s.Files.Structure, StructureJson(Other(version)));

        (await s.RunToSingleError()).Should().StartWith($"Structure file error ({s.Files.Structure})")
            .And.Contain($"version must be '{version}' (found '{Other(version)}').");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task PreviousStructureOfTheCurrentVersion_Fails(string version) => InScenario(version, async s =>
    {
        File.WriteAllText(s.Files.PreviousStructure, StructureJson(version));

        (await s.RunToSingleError()).Should().StartWith($"Structure file error ({s.Files.PreviousStructure})")
            .And.Contain($"version must be '{Other(version)}' (found '{version}').");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task NoVerificationStrategy_FailsAsSchemaAssetError(string version) => InScenario(version, async s =>
    {
        var result = await s.Run(withStrategy: false);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Text.StartsWith("Worksheet-structure schema asset error:"));
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task MissingSheet_Fails(string version) => InScenario(version, async s =>
    {
        s.Reader.ReadRows(s.Files.Previous, Sheet).Returns(_ => throw new ArgumentException("no such sheet"));

        (await s.RunToSingleError()).Should().Be("no such sheet");
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task AlreadyCancelledToken_Throws(string version) => InScenario(version, async s =>
    {
        var act = () => s.Run(new CancellationToken(canceled: true));

        await act.Should().ThrowAsync<OperationCanceledException>();
    });

    // ── allowedEmptyAnswersFullFilename: mirrors the CURRENT structure file ──

    private static void WriteAllowedEmpty(Scenario s, string version, string answer)
    {
        File.WriteAllText(s.AllowedEmpty, $$"""
            { "questionnaire": "clq", "version": "{{version}}", "allowedEmptyAnswers": [ { "answer": "{{answer}}" } ] }
            """);
        s.Settings["allowedEmptyAnswersFullFilename"] = s.AllowedEmpty;
    }

    [Theory]
    [InlineData("v01", new[] { "H5" })]
    [InlineData("v02", new[] { "H5", "K5" })]
    public Task AllowedEmpty_ListedQuestion_BlankCellsAreNotReported(string version, string[] blankCells) => InScenario(version, async s =>
    {
        s.SetCurrent(Rows(version, answer: "", stability: ""));
        (await s.RunToReport()).Findings.Select(f => f.CellAddresses).Should().Equal(blankCells);

        WriteAllowedEmpty(s, version, "X-01");
        (await s.RunToReport()).Findings.Should().BeEmpty();
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task AllowedEmpty_WrongVersionOrUnknownQuestion_Fails(string version) => InScenario(version, async s =>
    {
        WriteAllowedEmpty(s, Other(version), "X-01");
        (await s.RunToSingleError()).Should().StartWith($"Allowed-empty answers file error ({s.AllowedEmpty}): ")
            .And.Contain($"version must be '{version}'");

        WriteAllowedEmpty(s, version, "X-99");
        (await s.RunToSingleError()).Should().StartWith($"Allowed-empty answers file error ({s.AllowedEmpty}): ")
            .And.Contain("not in the empty template: X-99.");
    });
}
