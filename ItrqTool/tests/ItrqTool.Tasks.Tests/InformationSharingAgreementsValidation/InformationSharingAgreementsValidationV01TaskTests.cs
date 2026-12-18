using ClosedXML.Excel; // test fixture creation only
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;
using static ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation.IsaTestData;

namespace ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation;

// Task-level tests for InformationSharingAgreementsValidation_v01: parameter/input/file guards, the two
// structure files, severity overrides, the structure gate per file, the rows below the table, the
// cross-year rule, the checks wired end to end over a mocked reader, and cancellation. Workbook content
// comes from the mocked IExcelStructureReader; the files only need to exist.
public sealed class InformationSharingAgreementsValidationV01TaskTests
{
    private sealed record Inputs(string Current, string Template, string Previous, string Structure, string PreviousStructure);

    private static Inputs WriteInputs(string dir, string? structure = null, string? previousStructure = null)
    {
        var i = new Inputs(Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"),
            Path.Combine(dir, "previous.xlsx"), Path.Combine(dir, "isa-v01.json"), Path.Combine(dir, "isa-v01-prev.json"));
        foreach (var path in new[] { i.Current, i.Template, i.Previous })
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add(Sheet); wb.SaveAs(path); }
        File.WriteAllText(i.Structure, structure ?? StructureJson());
        File.WriteAllText(i.PreviousStructure, previousStructure ?? StructureJson());
        return i;
    }

    /// <summary>Table rows 4–7 with the Date DV on C/D; the named agreements fill rows 4, 5, ….</summary>
    private static Dictionary<string, ExcelCellStructure> Cells(params string[] names) => CellsWith(null, names);

    private static Dictionary<string, ExcelCellStructure> CellsWith(DateTime? firstCeased, params string[] names)
    {
        var cells = new Dictionary<string, ExcelCellStructure>();
        for (var row = 4; row <= 7; row++)
        {
            cells[$"C{row}"] = DateDv();
            cells[$"D{row}"] = DateDv();
        }
        for (var n = 0; n < names.Length; n++)
        {
            var row = 4 + n;
            cells[$"B{row}"] = Text(names[n]);
            cells[$"C{row}"] = DateDv(new DateTime(2023, 1, 1));
            if (n == 0 && firstCeased is not null) cells[$"D{row}"] = DateDv(firstCeased);
            cells[$"E{row}"] = Text("Scope");
        }
        return cells;
    }

    private static IExcelStructureReader Reader(
        Inputs i, Dictionary<string, ExcelCellStructure>? current = null,
        Dictionary<string, ExcelCellStructure>? template = null,
        Dictionary<string, ExcelCellStructure>? previous = null,
        IReadOnlyList<ExcelRowStructure>? currentRows = null)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadCells(i.Current, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(current ?? Cells("FS-ISAC"));
        reader.ReadCells(i.Template, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(template ?? Cells());
        reader.ReadCells(i.Previous, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(previous ?? Cells("FS-ISAC"));
        reader.ReadRows(i.Current, Sheet).Returns(currentRows ?? []);
        return reader;
    }

    private sealed class CapturingStrategy(Func<string, bool>? matches = null) : ISchemaVerificationStrategy
    {
        public List<(string FilePath, WorksheetStructureSchema Schema)> Calls { get; } = [];
        public int SchemaFormatVersion => 1;
        public WorksheetStructureResult Verify(
            WorksheetStructureSchema schema, IReadOnlyDictionary<string, ExcelCellStructure> headerCells, string filePath)
        {
            Calls.Add((filePath, schema));
            return matches is null || matches(filePath)
                ? WorksheetStructureResult.Match()
                : WorksheetStructureResult.Mismatch([new ValidationFinding(ValidationCheck.Structure,
                    FindingEvaluation.Fatal, "B3", null, null, null, null, "structure.unexpected-worksheet-structure: x")]);
        }
    }

    private static InformationSharingAgreementsValidationV01Task MakeTask(
        IExcelStructureReader reader, IEnumerable<ISchemaVerificationStrategy>? strategies = null) =>
        new(reader, strategies ?? [new CapturingStrategy()], NullLogger<InformationSharingAgreementsValidationV01Task>.Instance);

    private static TaskExecutionContext Ctx(
        string dir, Inputs i, out string reportPath, Dictionary<string, string>? extra = null, bool withStructures = true)
    {
        reportPath = Path.Combine(dir, "report.json");
        var parameters = new Dictionary<string, string>(extra ?? [], StringComparer.OrdinalIgnoreCase);
        if (withStructures)
        {
            parameters["currentStructureFullFilename"] = i.Structure;
            parameters["previousStructureFullFilename"] = i.PreviousStructure;
        }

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
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-isav01-task-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { await body(dir); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static async Task<ValidationReport> Report(string path) =>
        ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(path));

    [Fact]
    public void TaskType_IsCorrectString() =>
        MakeTask(Substitute.For<IExcelStructureReader>()).TaskType.Should().Be("InformationSharingAgreementsValidation_v01");

    [Fact]
    public Task ExecuteAsync_CleanResponse_WritesEmptyReport() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        var report = await Report(reportPath);
        report.Sheet.Should().Be(Sheet);
        report.TaskType.Should().Be("InformationSharingAgreementsValidation_v01");
        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    [Fact]
    public Task ExecuteAsync_MissingScope_IsReported_WithTheRequestedDataParameter() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var current = Cells("FS-ISAC");
        current.Remove("E4");
        var extra = new Dictionary<string, string> { ["requestedDataNotApplicable"] = "-" };

        await MakeTask(Reader(i, current: current)).ExecuteAsync(Ctx(dir, i, out var reportPath, extra), CancellationToken.None);

        var f = (await Report(reportPath)).Findings.Should().ContainSingle().Subject;
        (f.Check, f.Evaluation, f.CellAddresses, f.RequestedData).Should()
            .Be((ValidationCheck.MissingResponse, FindingEvaluation.Error, "E4", "-"));
    });

    [Fact]
    public Task ExecuteAsync_OrderIsPipeline_ThenRowsBelow_ThenNotListed() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var rows = new[] { new ExcelRowStructure(8, new Dictionary<string, ExcelCellStructure> { ["B"] = Text("Europol") }) };

        await MakeTask(Reader(i, current: Cells("FS-ISAC", "fs-isac"), previous: Cells("FS-ISAC", "ENISA"), currentRows: rows))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Select(f => (f.Check, f.Evaluation, f.CellAddresses)).Should().Equal(
            (ValidationCheck.SanityCheck, FindingEvaluation.Error, "B5"),
            (ValidationCheck.Structure, FindingEvaluation.Warning, "B8"),
            (ValidationCheck.MissingResponse, FindingEvaluation.Warning, "B4:B7"));
    });

    [Fact]
    public Task ExecuteAsync_ACeasedAgreement_NeedNotBeListedAgain() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        await MakeTask(Reader(i, current: Cells("FS-ISAC"), previous: CellsWith(new DateTime(2024, 6, 30), "ENISA", "FS-ISAC")))
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().BeEmpty();
    });

    [Fact]
    public Task ExecuteAsync_PreviousIsReadWithItsOwnStructureFile() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, previousStructure: StructureJson(headerRow: 9, firstRow: 10, lastRow: 11));
        var reader = Reader(i);
        reader.ReadCells(i.Previous, Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(new Dictionary<string, ExcelCellStructure>
        {
            ["B10"] = Text("ENISA"), ["C10"] = DateDv(new DateTime(2023, 1, 1)), ["E10"] = Text("Scope"),
        });
        var strategy = new CapturingStrategy();

        await MakeTask(reader, [strategy]).ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        reader.Received(1).ReadCells(i.Previous, Sheet, Arg.Is<IReadOnlyList<string>>(a => a[0] == "B10:B11"));
        strategy.Calls.Select(c => (c.FilePath, c.Schema.HeaderRow)).Should().Equal(
            (i.Current, 3), (i.Template, 3), (i.Previous, 9));
        (await Report(reportPath)).Findings.Should().ContainSingle().Which.CheckResult
            .Should().Contain("'ENISA'").And.Contain("(B10)");
    });

    [Fact]
    public Task ExecuteAsync_SeverityOverride_IsApplied() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "cross-year.agreement-not-listed=Error" };

        await MakeTask(Reader(i, previous: Cells("FS-ISAC", "ENISA")))
            .ExecuteAsync(Ctx(dir, i, out var reportPath, extra), CancellationToken.None);

        (await Report(reportPath)).Findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Error);
    });

    [Fact]
    public Task ExecuteAsync_StructureGate_ChecksAllThreeWorkbooks_AndAMismatchIsPrepended() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var current = Cells("FS-ISAC");
        current.Remove("E4");
        var strategy = new CapturingStrategy(matches: path => path != i.Previous);

        await MakeTask(Reader(i, current: current), [strategy])
            .ExecuteAsync(Ctx(dir, i, out var reportPath), CancellationToken.None);

        strategy.Calls.Select(c => c.FilePath).Should().Equal(i.Current, i.Template, i.Previous);
        strategy.Calls[0].Schema.Columns.Select(c => (c.Column, c.Row)).Should().Equal(
            ("B", 2), ("B", null), ("C", null), ("D", null), ("E", null));
        var report = await Report(reportPath);
        report.Findings.Select(f => (f.Evaluation, f.CellAddresses, f.RequestedData)).Should().Equal(
            (FindingEvaluation.Fatal, "B3", "N/A"), (FindingEvaluation.Error, "E4", "N/A"));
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
    public Task ExecuteAsync_StructureParametersMissing_FailNamingBoth() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _, withStructures: false), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Required parameter(s) missing or empty: currentStructureFullFilename, previousStructureFullFilename.");
    });

    [Fact]
    public Task ExecuteAsync_InputMissing_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var ctx = Ctx(dir, i, out _) with
        {
            InputPaths = new Dictionary<string, string> { ["currentResponse"] = i.Current, ["emptyTemplate"] = i.Template },
        };

        var result = await MakeTask(Reader(i)).ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Text == "Required input missing or empty: previousResponse.");
    });

    [Fact]
    public Task ExecuteAsync_FilesMissing_FailNamingThem() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        File.Delete(i.Previous);
        File.Delete(i.PreviousStructure);

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith("File(s) not found: ")
            .And.Contain("previousStructureFullFilename: ").And.Contain("previousResponse: ");
    });

    [Fact]
    public Task ExecuteAsync_InvalidPreviousStructureFile_FailsNamingIt() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir, previousStructure: StructureJson(questionnaire: "gcl"));

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith($"Structure file error ({i.PreviousStructure}):")
            .And.Contain("questionnaire must be 'isa' (found 'gcl').");
    });

    [Fact]
    public Task ExecuteAsync_InvalidSeverity_Fails() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "structure.agreement-row-gap=Loud" };

        var result = await MakeTask(Reader(i)).ExecuteAsync(Ctx(dir, i, out _, extra), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().StartWith("Invalid task parameter(s):");
    });

    [Fact]
    public Task ExecuteAsync_UnknownOverrideId_FailsBeforeReadingAnyWorkbook() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i);
        var extra = new Dictionary<string, string> { ["severityOverrides"] = "structure.incident-row-gap=Warning" };

        var result = await MakeTask(reader).ExecuteAsync(Ctx(dir, i, out _, extra), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Contain("unknown finding id(s): structure.incident-row-gap");
        reader.DidNotReceiveWithAnyArgs().ReadCells(default!, default!, default!);
    });

    [Fact]
    public Task ExecuteAsync_ReaderThrows_FailsWithTheMessage() => InTempDir(async dir =>
    {
        var i = WriteInputs(dir);
        var reader = Reader(i);
        reader.ReadCells(i.Previous, Sheet, Arg.Any<IReadOnlyList<string>>())
            .Returns(_ => throw new ArgumentException("Worksheet 'Information sharing agreements' was not found."));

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
