using FluentAssertions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Validation;
using static ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01.ClqTaskTestSupport;

namespace ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01;

// Task-level tests for ControlLevelQuestionValidation_v01 and _v02 (one theory per behaviour, run for both
// tasks): the two structure files (current/template and previous), the task settings as node parameters
// (allowed answers included), the structure gate (headers taken from the structure files), a previous
// response read with its own geometry, and a malformed previous key addressed at the previous XrefId column.
// Workbook content comes from the mocked IExcelStructureReader; the files only need to exist.
public sealed class ClqValidationTaskTests
{
    private static Task InTempDir(Func<string, Task> body) => ClqTaskTestSupport.InTempDir("ItrqTool-clq-task-tests", body);

    // A chapter row, a section row and one question right below it. The injected previous answer (F) must
    // equal the previous response's answer, or the previous-answer-altered finding fires.
    private static IReadOnlyList<ExcelRowStructure> Rows(
        string version, string answer = "1", string previousAnswer = "1", string? providedBy = null,
        string? xrefId = null, int chapterRow = 3, int sectionHeaderRow = 4, string xref = "X-01",
        string stability = "Yes", string text = "1.1) Question one")
    {
        var (p, x) = Letters(version);
        var question = new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = new(text, null, null, null),
            ["F"] = new(previousAnswer, null, null, null),
            ["H"] = new(answer, null, null, null),
            ["I"] = new("Strengths", null, null, null),
            ["J"] = new("Weaknesses", null, null, null),
            [providedBy ?? p] = new("Unit-A", null, null, null),
            [xrefId ?? x] = new(xref, null, null, null),
        };
        if (version == "v02") question["K"] = new(stability, null, null, null);
        return
        [
            new ExcelRowStructure(chapterRow, new Dictionary<string, ExcelCellStructure> { ["D"] = new("Chapter 1", null, null, null) }),
            new ExcelRowStructure(sectionHeaderRow, new Dictionary<string, ExcelCellStructure> { ["D"] = new("Section 1", null, null, null) }),
            new ExcelRowStructure(sectionHeaderRow + 1, question),
        ];
    }

    // ── checkLastYearsAnswerColumn: "Last Year's Answer" (F) against the answer in the previous workbook ──

    [Theory]
    [InlineData("v01", "true", new[] { "F5" })]
    [InlineData("v02", "true", new[] { "F5" })]
    [InlineData("v01", "false", new string[0])]
    [InlineData("v02", "false", new string[0])]
    public Task ExecuteAsync_CheckLastYearsAnswerColumn_SwitchesTheComparison(string version, string value, string[] cells) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var reader = Reader(version, i.Previous, Rows(version));
        reader.ReadRows(i.Current, Sheet).Returns(Rows(version, previousAnswer: "2"));
        var settings = DefaultSettings(version);
        settings["checkLastYearsAnswerColumn"] = value;

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath, settings), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        var findings = (await Report(reportPath)).Findings;
        findings.Select(f => f.CellAddresses).Should().Equal(cells);
        findings.Should().NotContain(f => f.Evaluation != FindingEvaluation.Information);
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_CheckLastYearsAnswerColumnMissing_Fails(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var settings = DefaultSettings(version);
        settings.Remove("checkLastYearsAnswerColumn");

        var result = await MakeTask(version, Reader(version)).ExecuteAsync(Ctx(dir, version, i, out _, settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Invalid task parameter(s): checkLastYearsAnswerColumn is required (true or false).");
    });

    // ── cross-year matching by XrefId only (PO decision 2026-12-21) ──

    // The wording differs from last year's AND from the template's, which used to be a text-diverged warning
    // without a deviation check.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_SameXrefIdOtherWording_IsComparedWithLastYear(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var reader = Reader(version, i.Previous, Rows(version, answer: "4", text: "7.3) Something else entirely"));
        reader.ReadRows(i.Current, Sheet).Returns(Rows(version, previousAnswer: "4", text: "1.1) zzz"));

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        (await Report(reportPath)).Findings.Select(f => (f.Check, f.Evaluation, f.CellAddresses)).Should().Equal(
            (ValidationCheck.FrozenValue, FindingEvaluation.Warning, "D5"),
            (ValidationCheck.Deviation, FindingEvaluation.Information, "H5"));
    });

    // Last year's wording under a new id used to be a lookalike warning.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_NewXrefIdKnownWording_HasNoBaseline(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var reader = Reader(version, i.Previous, Rows(version, answer: "4", xref: "X-77"));

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Evaluation == FindingEvaluation.Information && f.CellAddresses == Letters(version).XrefId + "5"
            && f.CheckResult == "No previous-year question has the identity key 'X-01'; new question with no cross-year baseline.");
    });

    // Every workbook reads the same rows (previousRows replaces the previous response's); no DV anywhere.
    private static IExcelStructureReader Reader(
        string version, string? previousPath = null, IReadOnlyList<ExcelRowStructure>? previousRows = null,
        IReadOnlyList<ExcelRowStructure>? rows = null)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(Arg.Any<string>(), Sheet).Returns(rows ?? Rows(version));
        if (previousPath is not null && previousRows is not null)
            reader.ReadRows(previousPath, Sheet).Returns(previousRows);
        reader.ReadCells(Arg.Any<string>(), Sheet, Arg.Any<IReadOnlyList<string>>())
              .Returns(new Dictionary<string, ExcelCellStructure>());
        return reader;
    }

    private static async Task<ValidationReport> Report(string reportPath) =>
        ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));

    private static string Messages(TaskResult result) => string.Join("; ", result.Messages.Select(m => m.Text));

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_ConsistentInputs_WritesEmptyReport_Succeeds(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);

        var result = await MakeTask(version, Reader(version)).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        var report = await Report(reportPath);
        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be($"ControlLevelQuestionValidation_{version}");
        report.Findings.Should().BeEmpty();
    });

    [Theory]
    [InlineData("v01", new[] { "D", "E", "F", "G", "H", "I", "J", "M", "N" })]
    [InlineData("v02", new[] { "D", "E", "F", "G", "H", "I", "J", "K", "N", "O" })]
    public Task ExecuteAsync_StructureGate_ChecksAllThreeFilesAgainstTheStructureFileHeaders(
        string version, string[] columns) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var strategy = new CapturingStrategy();

        await MakeTask(version, Reader(version), [strategy]).ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        strategy.Calls.Select(c => (c.FilePath, c.Schema.Questionnaire, c.Schema.QuestionnaireVersion))
            .Should().Equal((i.Current, "clq", version), (i.Template, "clq", version), (i.Previous, "clq", version));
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
        var previous = StructureJson(version, omitRole: "guidance");
        previous.Should().NotContain("\"guidance\"");
        var i = WriteInputs(dir, version, previousStructure: previous);

        var result = await MakeTask(version, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Structure file error ({i.PreviousStructure})")
            .And.Contain("columns.guidance is required.");
    });

    [Fact]
    public Task ExecuteAsync_V01_InvalidTaskParameters_FailWithOneMessageListingEveryProblem() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, "v01");
        var settings = new Dictionary<string, string>
        {
            ["allowedStabilityAnswers"] = "Yes;No",
            ["materialChangeExplanationTriggers"] = "Yes",
        };

        var result = await MakeTask("v01", Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, "v01", i, out _, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Invalid task parameter(s): allowedAnswers is required. " +
            "allowedStabilityAnswers is not used by this task; remove it. " +
            "deviationThreshold is required. checkLastYearsAnswerColumn is required (true or false). " +
            "materialChangeExplanationTriggers is not used by this task; remove it.");
    });

    [Fact]
    public Task ExecuteAsync_V02_StabilityAnswersMissing_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, "v02");
        var settings = DefaultSettings("v02");
        settings.Remove("allowedStabilityAnswers");

        var result = await MakeTask("v02", Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, "v02", i, out _, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Invalid task parameter(s): allowedStabilityAnswers is required.");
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

    // The threshold and the override come from the node: 1 → 4 deviates by 3 ≥ 2, reported as Warning
    // (default Information).
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_DeviationThresholdAndSeverityOverride_Apply(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var settings = DefaultSettings(version);
        settings["severityOverrides"] = "cross-year.answer-deviation=Warning";
        var reader = Reader(version, i.Previous, Rows(version, answer: "1"), rows: Rows(version, answer: "4"));

        var result = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Deviation && f.Evaluation == FindingEvaluation.Warning && f.CellAddresses == "H5"
            && f.CheckResult.Contains("(threshold 2): 1 → 4"));

        // A higher threshold: the same pair is not reported.
        settings["deviationThreshold"] = "4";
        var higher = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath2, settings: settings), CancellationToken.None);
        higher.Succeeded.Should().BeTrue(Messages(higher));
        (await Report(reportPath2)).Findings.Should().BeEmpty();
    });

    // The allowed answers come from the node, in the configured order.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_AllowedAnswers_ComeFromTheNode(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var reader = Reader(version, rows: Rows(version, answer: "5", previousAnswer: "5"));

        var rejected = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);
        rejected.Succeeded.Should().BeTrue(Messages(rejected));
        (await Report(reportPath)).Findings.Should().ContainSingle().Which.CheckResult.Should()
            .Be("Answer '5' at H5 is not in the allowed set [1, 2, 3, 4, N/A].");

        var settings = DefaultSettings(version);
        settings["allowedAnswers"] = "5;4;3;2;1";
        var accepted = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath2, settings: settings), CancellationToken.None);
        accepted.Succeeded.Should().BeTrue(Messages(accepted));
        (await Report(reportPath2)).Findings.Should().BeEmpty();
    });

    // v02: the stability answers come from the node.
    [Fact]
    public Task ExecuteAsync_V02_AllowedStabilityAnswers_ComeFromTheNode() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, "v02");
        var settings = DefaultSettings("v02");
        settings["allowedStabilityAnswers"] = "Maybe;No";

        var result = await MakeTask("v02", Reader("v02"))
            .ExecuteAsync(Ctx(dir, "v02", i, out var reportPath, settings: settings), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.CellAddresses == "K5" && f.CheckResult.Contains("Maybe"));
    });

    // The previous year's template placed providedBy and xrefId elsewhere and moved the section one row
    // down. Read with its own structure file, its question matches the current one by XrefId, so the
    // cross-year deviation check runs on it.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_PreviousWithOwnGeometry_IsReadWithItsStructureFile(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version,
            previousStructure: StructureJson(version, providedBy: "S", xrefId: "T", sectionHeaderRow: 5, lastDataRow: 7));
        var reader = Reader(version, i.Previous,
            Rows(version, answer: "4", providedBy: "S", xrefId: "T", sectionHeaderRow: 5),
            rows: Rows(version, answer: "1", previousAnswer: "4"));

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
            f.Check == ValidationCheck.Deviation && f.CellAddresses == "H5" && f.CheckResult.Contains("4 → 1"));
    });

    // Control: the same previous workbook read with the CURRENT structure file. Its section header stands one
    // row lower, which stops the run and is reported.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_PreviousWithOwnGeometry_ReadWithTheCurrentStructure_StopsAtTheHeader(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var reader = Reader(version, i.Previous,
            Rows(version, answer: "4", providedBy: "S", xrefId: "T", sectionHeaderRow: 5),
            rows: Rows(version, answer: "1", previousAnswer: "4"));

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        var report = await Report(reportPath);
        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle()
            .Which.CheckResult.Should().StartWith("Section header in the previous response at D4 is ");
    });

    // A malformed (duplicated) key in the previous response is addressed at the previous file's XrefId column.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_MalformedKeyInPrevious_IsReportedAtThePreviousXrefColumn(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version,
            previousStructure: StructureJson(version, providedBy: "S", xrefId: "T", sectionHeaderRow: 5, lastDataRow: 7));
        // The same key on rows 6 and 7 → Duplicate on both.
        IReadOnlyList<ExcelRowStructure> previousRows =
        [
            .. Rows(version, providedBy: "S", xrefId: "T", sectionHeaderRow: 5),
            new ExcelRowStructure(7, new Dictionary<string, ExcelCellStructure>
            {
                ["D"] = new("1.2) Question two", null, null, null), ["H"] = new("2", null, null, null),
                ["T"] = new("X-01", null, null, null),
            }),
        ];
        var reader = Reader(version, i.Previous, previousRows);

        var result = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        var malformed = (await Report(reportPath)).Findings
            .Where(f => f.CheckResult.StartsWith("Identity key in the previous response")).ToList();
        malformed.Select(f => f.CellAddresses).Should().Equal("T6", "T7");
        malformed.Should().OnlyContain(f => f.Evaluation == FindingEvaluation.Fatal && f.RequestedData == "N/A");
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

    // The current response leaves the answer (and on v02 the stability rating) of X-01 blank: reported
    // without the list, silent with it.
    [Theory]
    [InlineData("v01", new[] { "H5" })]
    [InlineData("v02", new[] { "H5", "K5" })]
    public Task ExecuteAsync_AllowedEmpty_ListedQuestion_BlankAnswer_IsNotReported(string version, string[] withoutList) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "allowed-empty.json");
        File.WriteAllText(listPath, AllowedEmptyJson(version, "clq", "X-01"));
        var reader = Reader(version);
        reader.ReadRows(i.Current, Sheet).Returns(Rows(version, answer: "", stability: ""));

        var without = await MakeTask(version, reader).ExecuteAsync(Ctx(dir, version, i, out var reportPath1), CancellationToken.None);
        without.Succeeded.Should().BeTrue(Messages(without));
        (await Report(reportPath1)).Findings.Select(f => f.CellAddresses).Should().BeEquivalentTo(withoutList);

        var with = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath2, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);
        with.Succeeded.Should().BeTrue(Messages(with));
        (await Report(reportPath2)).Findings.Should().BeEmpty();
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

    // The list mirrors the current structure file: an RLQ list (or another version) is refused.
    [Theory]
    [InlineData("v01", "rlq", "v01", "questionnaire must be 'clq'")]
    [InlineData("v02", "clq", "v01", "version must be 'v02'")]
    public Task ExecuteAsync_AllowedEmpty_WrongQuestionnaireOrVersion_Fails(
        string version, string listQuestionnaire, string listVersion, string expected) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "allowed-empty.json");
        File.WriteAllText(listPath, AllowedEmptyJson(listVersion, listQuestionnaire, "X-01"));

        var result = await MakeTask(version, Reader(version))
            .ExecuteAsync(Ctx(dir, version, i, out _, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith($"Allowed-empty answers file error ({listPath}): ").And.Contain(expected);
    });

    // A key the template does not have fails the task; CLQ keys are bare XrefIds, so qid:answerId never matches.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_AllowedEmpty_KeyNotInTemplate_FailsNamingIt(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "allowed-empty.json");
        File.WriteAllText(listPath, AllowedEmptyJson(version, "clq", "X-01", "X-99", "X-01:A-01"));

        var result = await MakeTask(version, Reader(version))
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error &&
            m.Text == $"Allowed-empty answers file error ({listPath}): not in the empty template: X-99, X-01:A-01.");
        File.Exists(reportPath).Should().BeFalse();
    });

    // A template with a blank key can't be trusted: the template check is skipped and the run reports the key.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ExecuteAsync_AllowedEmpty_MalformedTemplateKey_SkipsTheTemplateCheck(string version) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, version);
        var listPath = Path.Combine(dir, "allowed-empty.json");
        File.WriteAllText(listPath, AllowedEmptyJson(version, "clq", "X-99"));
        var reader = Reader(version);
        reader.ReadRows(i.Template, Sheet).Returns(Rows(version, xref: ""));

        var result = await MakeTask(version, reader)
            .ExecuteAsync(Ctx(dir, version, i, out var reportPath, settings: WithAllowedEmpty(version, listPath)), CancellationToken.None);

        result.Succeeded.Should().BeTrue(Messages(result));
        (await Report(reportPath)).Findings.Should().Contain(f =>
            f.Check == ValidationCheck.Structure && f.Evaluation == FindingEvaluation.Fatal
            && f.CheckResult.Contains("the empty template") && f.CheckResult.Contains("blank"));
    });
}

