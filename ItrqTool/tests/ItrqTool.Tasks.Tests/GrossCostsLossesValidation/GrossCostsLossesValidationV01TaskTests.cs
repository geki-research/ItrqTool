using ClosedXML.Excel; // test fixture creation only
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

// Task-level tests for GrossCostsLossesValidation_v01: parameter/input/file guards, the structure file,
// severity overrides, the structure gate, the label gate (halt), the rows below the table, the checks
// wired end to end over a mocked reader, and cancellation. Workbook content comes from the mocked
// IExcelStructureReader; the files only need to exist.
public sealed class GrossCostsLossesValidationV01TaskTests
{
    private sealed record Inputs(string Current, string Template, string Structure);

    private static Inputs WriteInputs(string dir, string? structure = null)
    {
        var i = new Inputs(Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"),
            Path.Combine(dir, "gcl-v01.json"));
        foreach (var path in new[] { i.Current, i.Template })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add(Sheet); wb.SaveAs(path); }
        File.WriteAllText(i.Structure, structure ?? StructureJson());
        return i;
    }

    /// <summary>Labels, fields, totals and table rows 10–13; one incident in row 10 unless empty.</summary>
    private static Dictionary<string, ExcelCellStructure> Cells(
        bool filled = true, string yearTypeLabel = "Year type", double? grossTotal = 3)
    {
        var cells = new Dictionary<string, ExcelCellStructure>
        {
            ["B3"] = Text("Reference year"), ["B4"] = Text(yearTypeLabel), ["B5"] = Text("Reference period"),
            ["B6"] = Text("Comments"), ["D7"] = Text("Total"),
            ["C4"] = ListCell(filled ? "Calendar year" : "", YearTypeList),
            ["C5"] = ListCell(filled ? "Jan-Dec" : "", PeriodList),
        };
        for (var row = 10; row <= 13; row++)
        {
            cells[$"B{row}"] = Number(row - 9);
            cells[$"C{row}"] = new ExcelCellStructure("", "Date", "1", null, DataValidationOperator: "GreaterThan");
        }
        if (filled)
        {
            cells["C3"] = Number(2025);
            if (grossTotal is not null) cells["E7"] = Number(grossTotal.Value);
            cells["F7"] = Number(0);
            cells["C10"] = new ExcelCellStructure("2025-03-01", "Date", "1", null, DataValidationOperator: "GreaterThan", NativeValue: new DateTime(2025, 3, 1));
            cells["D10"] = Text("INC-1");
            cells["E10"] = Number(3);
            cells["F10"] = Number(0);
        }
        return cells;
    }

    private static IExcelStructureReader Reader(
        Inputs i, Dictionary<string, ExcelCellStructure>? current = null,
        Dictionary<string, ExcelCellStructure>? template = null, IReadOnlyList<ExcelRowStructure>? currentRows = null)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadCells(i.Current, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(current ?? Cells());
        reader.ReadCells(i.Template, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(template ?? Cells(filled: false));
        reader.ReadRows(i.Current, Sheet).Returns(currentRows ?? []);
        return reader;
    }

    private sealed class CapturingStrategy(bool match = true) : ISchemaVerificationStrategy
    {
        public List<(string FilePath, WorksheetStructureSchema Schema)> Calls { get; } = [];
        public int SchemaFormatVersion => 1;
        public WorksheetStructureResult Verify(
            WorksheetStructureSchema schema, IReadOnlyDictionary<string, ExcelCellStructure> headerCells, string filePath)
        {
            Calls.Add((filePath, schema));
            return match
                ? WorksheetStructureResult.Match()
                : WorksheetStructureResult.Mismatch([new ValidationFinding(ValidationCheck.Structure,
                    FindingEvaluation.Fatal, "B9", null, null, null, null, "structure.unexpected-worksheet-structure: x")]);
        }
    }

    private static GrossCostsLossesValidationV01Task MakeTask(
        IExcelStructureReader reader, IEnumerable<ISchemaVerificationStrategy>? strategies = null) =>
        new(reader, strategies ?? [new CapturingStrategy()], NullLogger<GrossCostsLossesValidationV01Task>.Instance);

    private static TaskExecutionContext Ctx(
        string dir, Inputs i, out string reportPath, Dictionary<string, string>? extra = null, bool withStructure = true)
    {
        reportPath = Path.Combine(dir, "report.json");
        var parameters = new Dictionary<string, string>(extra ?? [], StringComparer.OrdinalIgnoreCase);
        if (withStructure) parameters["structureFullFilename"] = i.Structure;

        return new TaskExecutionContext(
            TaskId: "validate",
            InputPaths: new Dictionary<string, string> { ["currentResponse"] = i.Current, ["emptyTemplate"] = i.Template },
            OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
            Logger: NullLogger.Instance,
            WorkingDirectory: dir)
        {
            Parameters = parameters
        };
    }

    private static async Task InTempDir(Func<string, Task> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv01-task-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { await body(dir); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static async Task<ValidationReport> Report(string path) =>
        ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(path));

    [Fact]
    public void TaskType_IsCorrectString() =>
        MakeTask(Substitute.For<IExcelStructureReader>()).TaskType.Should().Be("GrossCostsLossesValidation_v01");

    [Fact]
    public Task ExecuteAsync_CleanResponse_WritesEmptyReport() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        var report = await Report(reportPath);
        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be("GrossCostsLossesValidation_v01");
        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    [Fact]
    public Task ExecuteAsync_SumMismatch_IsReported_WithTheRequestedDataParameter() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var extra = new Dictionary<string, string> { ["requestedDataNotApplicable"] = "-" };

        await MakeTask(Reader(i, current: Cells(grossTotal: 4)))
            .ExecuteAsync(Ctx(dir, i, out var reportPath, extra), CancellationToken.None);

        var f = (await Report(reportPath)).Findings.Should().ContainSingle().Subject;
        (f.Check, f.Evaluation, f.CellAddresses, f.RequestedData).Should()
            .Be((ValidationCheck.SanityCheck, FindingEvaluation.Error, "E7", "-"));
    });

    [Fact]
    public Task ExecuteAsync_SeverityOverride_IsApplied() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "sanity.total-gross-costs.sum-mismatch=Warning" };

        await MakeTask(Reader(i, current: Cells(grossTotal: 4)))
            .ExecuteAsync(Ctx(dir, i, out var reportPath, extra), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Warning);
    });

    [Fact]
    public Task ExecuteAsync_RowBelowTheTable_IsAWarningAfterTheOtherFindings() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var rows = new[] { new ExcelRowStructure(14, new Dictionary<string, ExcelCellStructure> { ["D"] = Text("INC-9") }) };

        await MakeTask(Reader(i, current: Cells(grossTotal: 4), currentRows: rows))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Select(f => (f.Evaluation, f.CellAddresses)).Should().Equal(
            (FindingEvaluation.Error, "E7"), (FindingEvaluation.Warning, "D14"));
    });

    [Fact]
    public Task ExecuteAsync_WrongLabel_HaltsWithOnlyTheGateFinding() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var rows = new[] { new ExcelRowStructure(14, new Dictionary<string, ExcelCellStructure> { ["D"] = Text("INC-9") }) };

        var result = await MakeTask(Reader(i, current: Cells(yearTypeLabel: "Type of year", grossTotal: 4), currentRows: rows))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = await Report(reportPath);
        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Check = ValidationCheck.Structure, Evaluation = FindingEvaluation.Fatal, CellAddresses = "B4",
        });
    });

    [Fact]
    public Task ExecuteAsync_StructureGate_ChecksBothWorkbooks_AndAMismatchIsPrepended() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var strategy = new CapturingStrategy(match: false);

        await MakeTask(Reader(i, current: Cells(grossTotal: 4)), [strategy])
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        strategy.Calls.Select(c => c.FilePath).Should().Equal(i.Current, i.Template);
        strategy.Calls[0].Schema.Columns.Select(c => (c.Column, c.Row)).Should().Equal(
            ("B", 2), ("B", null), ("C", null), ("D", null), ("E", null), ("F", null));
        var report = await Report(reportPath);
        report.Findings.Select(f => (f.Evaluation, f.CellAddresses, f.RequestedData)).Should().Equal(
            (FindingEvaluation.Fatal, "B9", "N/A"), (FindingEvaluation.Fatal, "B9", "N/A"),
            (FindingEvaluation.Error, "E7", "N/A"));
        report.Halted.Should().BeNull("the worksheet-structure gate does not halt");
    });

    [Fact]
    public Task ExecuteAsync_NoVerificationStrategy_FailsAsSchemaAssetError() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i), []).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Text.StartsWith("Worksheet-structure schema asset error:"));
    });

    [Fact]
    public Task ExecuteAsync_StructureParameterMissing_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _, withStructure: false), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text
            .Should().Be("Required parameter(s) missing or empty: structureFullFilename.");
    });

    [Fact]
    public Task ExecuteAsync_InputMissing_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var ctx = Ctx(dir, i, out _) with { InputPaths = new Dictionary<string, string> { ["currentResponse"] = i.Current } };

        var result = await MakeTask(Reader(i)).ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Text == "Required input missing or empty: emptyTemplate.");
    });

    [Fact]
    public Task ExecuteAsync_FilesMissing_FailNamingThem() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        File.Delete(i.Template);
        File.Delete(i.Structure);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith("File(s) not found: ")
            .And.Contain("structureFullFilename: ").And.Contain("emptyTemplate: ");
    });

    [Fact]
    public Task ExecuteAsync_InvalidStructureFile_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, structure: StructureJson(questionnaire: "rle"));

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith($"Structure file error ({i.Structure}):")
            .And.Contain("questionnaire must be 'gcl' (found 'rle').");
    });

    [Fact]
    public Task ExecuteAsync_InvalidSeverity_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "structure.incident-row-gap=Loud" };

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _, extra), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith("Invalid task parameter(s):");
    });

    [Fact]
    public Task ExecuteAsync_UnknownOverrideId_FailsBeforeReadingAnyWorkbook() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "cross-year.answer-changed=Warning" };

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out _, extra), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Contain("unknown finding id(s): cross-year.answer-changed");
        reader.DidNotReceiveWithAnyArgs().ReadCells(default!, default!, default!);
    });

    [Fact]
    public Task ExecuteAsync_ReaderThrows_FailsWithTheMessage() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i);
        reader.ReadRows(i.Current, Sheet).Returns(_ => throw new ArgumentException("Worksheet 'Gross costs and losses' was not found."));

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Contain("was not found");
    });

    [Fact]
    public Task ExecuteAsync_AlreadyCancelledToken_Throws() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    });
}
