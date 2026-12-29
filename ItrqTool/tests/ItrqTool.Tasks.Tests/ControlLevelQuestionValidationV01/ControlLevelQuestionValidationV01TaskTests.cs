using FluentAssertions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Validation;
using static ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01.ClqTaskTestSupport;

namespace ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01;

/// <summary>
/// Black-box smoke for the CLQ_v01 task: canonical TaskType, success path writes a
/// deserializable report carrying the canonical taskType plus findings, a Fatal finding
/// does not fail the task, zero questions still succeeds, and the failure / cancellation
/// paths behave. Structure-file and settings behaviour shared with v02: <see cref="ClqValidationTaskTests"/>.
/// </summary>
public sealed class ControlLevelQuestionValidationV01TaskTests
{
    private const string V = "v01";

    private static Task InTempDir(Func<string, Task> body) => ClqTaskTestSupport.InTempDir("ItrqTool-clqv01-tests", body);

    // Rows that parse to one current question with a BLANK identity key → malformed key →
    // one XrefId-empty (Fatal) finding per workbook.
    private static IReadOnlyList<ExcelRowStructure> MalformedKeyRows() =>
    [
        new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure> { ["D"] = new("Chapter 1", null, null, null) }),
        new ExcelRowStructure(4, new Dictionary<string, ExcelCellStructure> { ["D"] = new("Section 1", null, null, null) }),
        new ExcelRowStructure(5, new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = new("1.1) What is risk?", null, null, null),
            ["H"] = new("1", null, null, null)
            // no "N" cell → XrefId blank → malformed
        })
    ];

    // DvPatcher re-reads the answer column over the question-row span; stub it to a
    // non-null (empty) result so the pipeline can run when there are questions.
    private static void StubReadCells(IExcelStructureReader reader) =>
        reader.ReadCells(Arg.Any<string>(), Sheet, Arg.Any<IReadOnlyList<string>>())
              .Returns(new Dictionary<string, ExcelCellStructure>());

    private static IExcelStructureReader MalformedKeyReader()
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(Arg.Any<string>(), Sheet).Returns(MalformedKeyRows());
        StubReadCells(reader);
        return reader;
    }

    // ── TaskType is the canonical v01 string ─────────────────────────────────────

    [Fact]
    public void TaskType_IsCanonicalV01()
    {
        MakeTask(V, Substitute.For<IExcelStructureReader>()).TaskType.Should().Be("ControlLevelQuestionValidation_v01");
    }

    // ── Success path: report written, deserializable, canonical taskType, ≥1 finding ─

    [Fact]
    public Task ExecuteAsync_ValidInputs_WritesDeserializableReport_CanonicalTaskType_WithFindings() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V);

        var result = await MakeTask(V, MalformedKeyReader()).ExecuteAsync(Ctx(dir, V, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        File.Exists(reportPath).Should().BeTrue();

        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be("ControlLevelQuestionValidation_v01");
        report.Findings.Should().NotBeEmpty();
    });

    // ── RequestedData: CLQ has no requested-type column → the not-applicable text ─

    [Theory]
    [InlineData(null, "N/A")]
    [InlineData("-", "-")]
    public Task ExecuteAsync_Findings_RequestedData_IsTheNotApplicableText(string? parameter, string expected) => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V);
        var settings = DefaultSettings(V);
        if (parameter is not null)
            settings["requestedDataNotApplicable"] = parameter;

        (await MakeTask(V, MalformedKeyReader()).ExecuteAsync(Ctx(dir, V, i, out var reportPath, settings), CancellationToken.None))
            .Succeeded.Should().BeTrue();

        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().NotBeEmpty().And.OnlyContain(f => f.RequestedData == expected);
    });

    // ── Fatal finding does NOT fail the task ─────────────────────────────────────

    [Fact]
    public Task ExecuteAsync_FatalFinding_DoesNotFailTask() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V);

        var result = await MakeTask(V, MalformedKeyReader()).ExecuteAsync(Ctx(dir, V, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().Contain(f => f.Evaluation == FindingEvaluation.Fatal);
    });

    // ── Zero findings → empty report, still succeeds ─────────────────────────────

    [Fact]
    public Task ExecuteAsync_NoQuestions_WritesEmptyReport_Succeeds() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V);
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(Arg.Any<string>(), Sheet).Returns(MalformedKeyRows().Take(2).ToList());   // the headers only

        var result = await MakeTask(V, reader).ExecuteAsync(Ctx(dir, V, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Findings.Should().BeEmpty();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Info);
    });

    // ── Missing input file → Succeeded:false ─────────────────────────────────────

    [Fact]
    public Task ExecuteAsync_MissingInputFile_Fails() => InTempDir(async dir =>
    {
        // Do not create the current-response workbook.
        var i = WriteInputs(dir, V, createCurrent: false);

        var result = await MakeTask(V, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, V, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m =>
            m.Severity == MessageSeverity.Error && m.Text.Contains("currentResponse"));
    });

    // ── Invalid task settings → Succeeded:false ──────────────────────────────────

    [Fact]
    public Task ExecuteAsync_InvalidSettings_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V);
        var settings = DefaultSettings(V);
        settings["deviationThreshold"] = "0";

        var result = await MakeTask(V, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, V, i, out _, settings), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Be("Invalid task parameter(s): deviationThreshold must be greater than 0 (found 0).");
    });

    // ── Cancellation propagates ──────────────────────────────────────────────────

    [Fact]
    public Task ExecuteAsync_AlreadyCancelledToken_Throws() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V);
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(Arg.Any<string>(), Sheet).Returns([]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () => await MakeTask(V, reader).ExecuteAsync(Ctx(dir, V, i, out _), cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
    });
}
