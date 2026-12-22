using ClosedXML.Excel; // test fixture creation only
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;
using V02 = ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclV02TestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

// Task-level tests for GrossCostsLossesValidation_v02 over a mocked reader: the v02 structure file (a
// v01 file is refused), the gates, the halt, the v02 checks wired end to end, overrides of the new ids,
// the rows below the table, the parameter guards and cancellation. The pipeline itself is
// GclValidationRunner, shared with v01 (whose task tests cover the remaining guards).
public sealed class GrossCostsLossesValidationV02TaskTests
{
    private sealed record Inputs(string Current, string Template, string Structure);

    private static Inputs WriteInputs(string dir, string? structure = null)
    {
        var i = new Inputs(Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"),
            Path.Combine(dir, "gcl-v02.json"));
        foreach (var path in new[] { i.Current, i.Template })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add(Sheet); wb.SaveAs(path); }
        File.WriteAllText(i.Structure, structure ?? V02.StructureJson());
        return i;
    }

    /// <summary>Labels, fields, totals (E7/F7) and table rows 10–13; one incident in row 10 unless empty.</summary>
    private static Dictionary<string, ExcelCellStructure> Cells(
        bool filled = true, string totalsLabel = "Total", double? grossTotal = 3, string lei = V02.Lei1)
    {
        var cells = new Dictionary<string, ExcelCellStructure>
        {
            ["B3"] = Text("Reference year"), ["B4"] = Text("Year type"), ["B5"] = Text("Reference period"),
            ["B6"] = Text("Comments"), ["D7"] = Text(totalsLabel),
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
            cells["F7"] = Number(1);
            cells["C10"] = new ExcelCellStructure("2025-09-01", "Date", "1", null, DataValidationOperator: "GreaterThan", NativeValue: new DateTime(2025, 9, 1));
            cells["D10"] = Text("INC-1");
            cells["E10"] = Text("CA-1");
            cells["F10"] = Number(3);
            cells["G10"] = Number(1);
            cells["H10"] = Text(V02.Lei2);
            cells["I10"] = Text(lei);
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

    private static GrossCostsLossesValidationV02Task MakeTask(
        IExcelStructureReader reader, IEnumerable<ISchemaVerificationStrategy>? strategies = null) =>
        new(reader, strategies ?? [new CapturingStrategy()], NullLogger<GrossCostsLossesValidationV02Task>.Instance);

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
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv02-task-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { await body(dir); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static async Task<ValidationReport> Report(string path) =>
        ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(path));

    [Fact]
    public void TaskType_IsCorrectString() =>
        MakeTask(Substitute.For<IExcelStructureReader>()).TaskType.Should().Be("GrossCostsLossesValidation_v02");

    [Fact]
    public Task ExecuteAsync_CleanResponse_WritesEmptyReport() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        var report = await Report(reportPath);
        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be("GrossCostsLossesValidation_v02");
        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    [Fact]
    public Task ExecuteAsync_SumMismatchAndBadLei_AreReported_TotalAtE7AgainstColumnF() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        await MakeTask(Reader(i, current: Cells(grossTotal: 4, lei: V02.BadChecksumLei)))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        var findings = (await Report(reportPath)).Findings;
        findings.Select(f => (f.Check, f.Evaluation, f.CellAddresses)).Should().Equal(
            (ValidationCheck.SanityCheck, FindingEvaluation.Error, "E7"),
            (ValidationCheck.SanityCheck, FindingEvaluation.Warning, "I10"));
        findings[0].CheckResult.Should().Be("Total at E7 (4) does not equal the sum of the incident rows F10:F13 (3).");
    });

    [Fact]
    public Task ExecuteAsync_SeverityOverride_OfANewId_IsApplied() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "input-cell.affected-entity-lei.invalid=Error" };

        await MakeTask(Reader(i, current: Cells(lei: "not-an-lei")))
            .ExecuteAsync(Ctx(dir, i, out var reportPath, extra), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Error);
    });

    [Fact]
    public Task ExecuteAsync_OverrideOfARetiredV01Id_IsUnknown() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "input-cell.incident-reference.duplicate=Warning" };

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _, extra), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .Contain("unknown finding id(s): input-cell.incident-reference.duplicate");
    });

    [Fact]
    public Task ExecuteAsync_RowBelowTheTable_IsAWarningAfterTheOtherFindings() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var rows = new[] { new ExcelRowStructure(14, new Dictionary<string, ExcelCellStructure> { ["I"] = Text(V02.Lei1) }) };

        await MakeTask(Reader(i, current: Cells(grossTotal: 4), currentRows: rows))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Select(f => (f.Evaluation, f.CellAddresses)).Should().Equal(
            (FindingEvaluation.Error, "E7"), (FindingEvaluation.Warning, "I14"));
    });

    [Fact]
    public Task ExecuteAsync_WrongTotalsLabel_HaltsWithOnlyTheGateFinding() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i, current: Cells(totalsLabel: "Totals", grossTotal: 4)))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var report = await Report(reportPath);
        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Check = ValidationCheck.Structure, Evaluation = FindingEvaluation.Fatal, CellAddresses = "D7",
        });
    });

    [Fact]
    public Task ExecuteAsync_StructureGate_ChecksTheEightHeadersOfBothWorkbooks() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var strategy = new CapturingStrategy(match: false);

        await MakeTask(Reader(i), [strategy]).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        strategy.Calls.Select(c => c.FilePath).Should().Equal(i.Current, i.Template);
        strategy.Calls[0].Schema.QuestionnaireVersion.Should().Be("v02");
        strategy.Calls[0].Schema.Columns.Select(c => c.Column).Should().Equal("B", "B", "C", "D", "E", "F", "G", "H", "I");
        var report = await Report(reportPath);
        report.Findings.Select(f => (f.Evaluation, f.CellAddresses)).Should().Equal(
            (FindingEvaluation.Fatal, "B9"), (FindingEvaluation.Fatal, "B9"));
        report.Halted.Should().BeNull("the worksheet-structure gate does not halt");
    });

    [Fact]
    public Task ExecuteAsync_V01StructureFile_IsRefused() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, structure: StructureJson());

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith($"Structure file error ({i.Structure}):")
            .And.Contain("version must be 'v02' (found 'v01').");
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
    public Task ExecuteAsync_FilesMissing_FailNamingThem() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        File.Delete(i.Current);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith("File(s) not found: ")
            .And.Contain("currentResponse: ");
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
