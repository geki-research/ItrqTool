using FluentAssertions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Tasks.Validation;
using static ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01.ClqTaskTestSupport;

namespace ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV02;

/// <summary>
/// Black-box smoke for the CLQ_v02 task: TaskType, success path, missing input, cancellation. Structure-file
/// and settings behaviour shared with v01: <see cref="ControlLevelQuestionValidationV01.ClqValidationTaskTests"/>.
/// </summary>
public sealed class ControlLevelQuestionValidationV02TaskTests
{
    private const string V = "v02";

    private static Task InTempDir(Func<string, Task> body) => ControlLevelQuestionValidationV01.ClqTaskTestSupport.InTempDir("ItrqTool-clqv02-tests", body);

    // Two questions with valid answers and stability values. Using the same rows for
    // all three workbooks keeps within-year structure and cross-year alignment clean
    // so no config-level failure can block the task.
    private static IReadOnlyList<ExcelRowStructure> ValidQuestionRows() =>
    [
        new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = new("Chapter 1", null, null, null),
        }),
        new ExcelRowStructure(4, new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = new("Section 1", null, null, null),
        }),
        new ExcelRowStructure(5, new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = new("1.1) Question one",   null, null, null),
            ["H"] = new("1",                   null, null, null),
            ["I"] = new("Strengths text",      null, null, null),
            ["K"] = new("Yes",                 null, null, null),
            ["N"] = new("OrgUnit",             null, null, null),
            ["O"] = new("XREF-001",            null, null, null),
        }),
        new ExcelRowStructure(6, new Dictionary<string, ExcelCellStructure>
        {
            ["D"] = new("1.2) Question two",   null, null, null),
            ["H"] = new("3",                   null, null, null),
            ["I"] = new("Strengths2",          null, null, null),
            ["J"] = new("Weaknesses2",         null, null, null),
            ["K"] = new("No",                  null, null, null),
            ["N"] = new("OrgUnit",             null, null, null),
            ["O"] = new("XREF-002",            null, null, null),
        }),
    ];

    // ReadCells stub: returns DV cells for H5:H6 and K5:K6 ranges.
    // DvPatcher looks up by address; extra entries are ignored.
    private static IReadOnlyDictionary<string, ExcelCellStructure> DvCells() =>
        new Dictionary<string, ExcelCellStructure>
        {
            ["H5"] = new(null, "List", "\"1,2,3,4,N/A\"", null),
            ["H6"] = new(null, "List", "\"1,2,3,4,N/A\"", null),
            ["K5"] = new(null, "List", "\"Yes,No\"",      null),
            ["K6"] = new(null, "List", "\"Yes,No\"",      null),
        };

    // ── TaskType ─────────────────────────────────────────────────────────────────

    [Fact]
    public void TaskType_IsCorrectString()
    {
        MakeTask(V, Substitute.For<IExcelStructureReader>()).TaskType.Should().Be("ControlLevelQuestionValidation_v02");
    }

    // ── Success smoke ─────────────────────────────────────────────────────────────

    [Fact]
    public Task ExecuteAsync_ValidInputs_WritesDeserializableReport_Succeeds() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V);
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(Arg.Any<string>(), Sheet).Returns(ValidQuestionRows());
        reader.ReadCells(Arg.Any<string>(), Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(DvCells());

        var result = await MakeTask(V, reader).ExecuteAsync(Ctx(dir, V, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        File.Exists(reportPath).Should().BeTrue();

        var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be("ControlLevelQuestionValidation_v02");
    });

    // ── Failure path: missing input key ──────────────────────────────────────────

    [Fact]
    public Task ExecuteAsync_MissingInputKey_Fails_WithErrorMessage() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V, createCurrent: false);

        // Omit currentResponse from InputPaths → TryGetInput returns false.
        var result = await MakeTask(V, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, V, i, out _, withCurrentInput: false), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m =>
            m.Severity == MessageSeverity.Error && m.Text.Contains("currentResponse"));
    });

    // ── Cancellation propagates ──────────────────────────────────────────────────

    [Fact]
    public Task ExecuteAsync_AlreadyCancelledToken_Throws() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, V);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () => await MakeTask(V, Substitute.For<IExcelStructureReader>())
            .ExecuteAsync(Ctx(dir, V, i, out _), cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
    });
}
