using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Tasks;

namespace ItrqTool.Tasks.Tests;

public sealed class StaticValueInjectTaskTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "ItrqTool-staticvalueinject-task-tests", Guid.NewGuid().ToString("N"));

    private readonly string _template;
    private readonly IExcelStructureReader _reader = Substitute.For<IExcelStructureReader>();
    private readonly IExcelTemplateWriter _writer = Substitute.For<IExcelTemplateWriter>();
    private IReadOnlyList<SheetWriteBatch>? _written;

    public StaticValueInjectTaskTests()
    {
        Directory.CreateDirectory(_dir);
        _template = Path.Combine(_dir, "template.xlsx");
        File.WriteAllText(_template, "stub — the reader and writer are substitutes");
        _reader.GetWorksheetNames(_template).Returns(["RLE", "General Data"]);
        _reader.ReadCells(_template, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>())
            .Returns(new Dictionary<string, ExcelCellStructure>(StringComparer.OrdinalIgnoreCase));
        _writer.When(w => w.PopulateSheets(Arg.Any<string>(), Arg.Any<IReadOnlyList<SheetWriteBatch>>(), Arg.Any<string>()))
            .Do(ci => _written = ci.ArgAt<IReadOnlyList<SheetWriteBatch>>(1));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Output => Path.Combine(_dir, "output.xlsx");

    private string WriteValues(string json, string name = "values.json")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, json);
        return path;
    }

    private static string OneSheet(string sheetName, params string[] entries)
        => $$"""{ "sheets": [ { "sheetName": "{{sheetName}}", "entries": [ {{string.Join(", ", entries)}} ] } ] }""";

    private TaskExecutionContext Ctx(string? valuesPath, string? templatePath = null)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (valuesPath is not null) parameters["valuesFullFilename"] = valuesPath;
        var inputs = new Dictionary<string, string>();
        if (templatePath is not null) inputs["targetTemplate"] = templatePath;
        return new TaskExecutionContext(
            TaskId: "svi",
            InputPaths: inputs,
            OutputPaths: new Dictionary<string, string> { ["output"] = Output },
            Logger: NullLogger.Instance,
            WorkingDirectory: _dir)
        { Parameters = parameters };
    }

    private Task<TaskResult> Run(TaskExecutionContext ctx, CancellationToken ct = default)
        => new StaticValueInjectTask(_reader, _writer, NullLogger<StaticValueInjectTask>.Instance).ExecuteAsync(ctx, ct);

    private void TargetDv(string sheet, Dictionary<string, ExcelCellStructure> cells)
        => _reader.ReadCells(_template, sheet, Arg.Any<IReadOnlyList<string>>())
            .Returns(new Dictionary<string, ExcelCellStructure>(cells, StringComparer.OrdinalIgnoreCase));

    // ── Success ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task TwoSheets_EveryType_WrittenInOnePopulateSheetsCall()
    {
        var values = WriteValues("""
            { "sheets": [
                { "sheetName": "RLE", "entries": [
                    { "address": "G2", "type": "number",  "value": 42 },
                    { "address": "I2", "type": "text",    "value": "Line 1[[↵]]Line 2" },
                    { "address": "K2", "type": "boolean", "value": true } ] },
                { "sheetName": "General Data", "entries": [
                    { "address": "H5", "type": "date",  "value": "2025-12-31" },
                    { "address": "J2", "type": "empty", "value": null } ] } ] }
            """);

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeTrue();
        _writer.Received(1).PopulateSheets(_template, Arg.Any<IReadOnlyList<SheetWriteBatch>>(), Output);
        _written.Should().NotBeNull();
        _written!.Select(b => b.SheetName).Should().Equal("RLE", "General Data");
        _written[0].Cells.Should().Equal(
            new CellWriteEntry(2, "G", "42", 42d),
            new CellWriteEntry(2, "I", "Line 1\nLine 2", "Line 1\nLine 2"),
            new CellWriteEntry(2, "K", "TRUE", true));
        _written[1].Cells.Should().Equal(
            new CellWriteEntry(5, "H", "2025-12-31", new DateTime(2025, 12, 31)),
            new CellWriteEntry(2, "J", "", null));
        result.Messages.Should().ContainSingle().Which.Should().Match<TaskMessage>(m =>
            m.Severity == MessageSeverity.Info
            && m.Text == "Injected 5 cell(s) into 2 sheet(s) ('RLE', 'General Data') from 'values.json'.");
        _reader.DidNotReceive().ReadCells(Arg.Is<string>(p => p != _template), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>());
    }

    [Fact]
    public async Task SheetNames_MatchTheWorkbookCaseInsensitively()
    {
        var values = WriteValues(OneSheet("rle", """{ "address": "G2", "type": "number", "value": 1 }"""));

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeTrue();
        _written!.Should().ContainSingle().Which.SheetName.Should().Be("rle");
    }

    [Fact]
    public async Task RelativeValuesPath_ResolvesAgainstAppBaseDirectory()
    {
        var relDir = Path.Combine("svi-task-tests", Guid.NewGuid().ToString("N"));
        var absDir = Path.Combine(AppContext.BaseDirectory, relDir);
        Directory.CreateDirectory(absDir);
        try
        {
            File.WriteAllText(Path.Combine(absDir, "values.json"),
                OneSheet("RLE", """{ "address": "G2", "type": "number", "value": 1 }"""));

            var result = await Run(Ctx(Path.Combine(relDir, "values.json"), _template));

            result.Succeeded.Should().BeTrue();
            _written!.Should().ContainSingle();
        }
        finally { Directory.Delete(absDir, recursive: true); }
    }

    // ── Failures before any workbook IO ───────────────────────────────────────

    [Fact]
    public async Task MissingParameter_Fails()
    {
        var result = await Run(Ctx(valuesPath: null, _template));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Required parameter(s) missing or empty: valuesFullFilename.");
        _reader.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task MissingInput_Fails()
    {
        var result = await Run(Ctx(WriteValues("{}"), templatePath: null));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be("Required input missing or empty: targetTemplate.");
    }

    [Fact]
    public async Task MissingFiles_AllListedInOneError()
    {
        var result = await Run(Ctx(Path.Combine(_dir, "nope.json"), Path.Combine(_dir, "nope.xlsx")));

        result.Succeeded.Should().BeFalse();
        var text = result.Messages.Should().ContainSingle().Which.Text;
        text.Should().StartWith("File(s) not found: ").And.Contain("nope.json").And.Contain("nope.xlsx");
        _reader.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task ParseErrors_EachAnError_WorkbookNeverOpened()
    {
        var values = WriteValues(OneSheet("RLE",
            """{ "address": "G2", "type": "number", "value": "42" }""",
            """{ "address": "G3", "type": "colour", "value": 1 }"""));

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().HaveCount(2).And.OnlyContain(m => m.Severity == MessageSeverity.Error);
        result.Messages.Select(m => m.Text).Should().Contain(t => t.StartsWith("sheets[0] 'RLE' entries[0] (G2):"));
        result.Messages.Select(m => m.Text).Should().Contain(t => t.StartsWith("sheets[0] 'RLE' entries[1] (G3):"));
        _reader.ReceivedCalls().Should().BeEmpty();
        _writer.ReceivedCalls().Should().BeEmpty();
    }

    // ── Sheets ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task MissingSheets_AllListedWithAvailable_NothingReadOrWritten()
    {
        var values = WriteValues("""
            { "sheets": [
                { "sheetName": "RLE",     "entries": [ { "address": "G2", "type": "number", "value": 1 } ] },
                { "sheetName": "Missing1", "entries": [ { "address": "G2", "type": "number", "value": 1 } ] },
                { "sheetName": "Missing2", "entries": [ { "address": "G2", "type": "number", "value": 1 } ] } ] }
            """);

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Worksheet(s) not found in the target template: 'Missing1', 'Missing2'. Available: 'RLE', 'General Data'.");
        _reader.DidNotReceive().ReadCells(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>());
        _writer.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task UnreadableTemplate_Fails_WithTheReaderMessage()
    {
        _reader.GetWorksheetNames(_template).Throws(new IOException("file is locked"));
        var values = WriteValues(OneSheet("RLE", """{ "address": "G2", "type": "number", "value": 1 }"""));

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be("file is locked");
    }

    // ── DV gate ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task InlineListDv_ConformingWritten_NonConformingSkippedAsError()
    {
        TargetDv("RLE", new()
        {
            ["G2"] = new(null, "List", "\"Yes,No\"", null),
            ["G3"] = new(null, "List", "\"Yes,No\"", null),
        });
        var values = WriteValues(OneSheet("RLE",
            """{ "address": "G2", "type": "text", "value": "Yes" }""",
            """{ "address": "G3", "type": "text", "value": "Maybe" }"""));

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeTrue();
        _written!.Single().Cells.Should().Equal(new CellWriteEntry(2, "G", "Yes", "Yes"));
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().StartWith("'RLE'!G3: value 'Maybe' does not conform");
    }

    [Fact]
    public async Task RangeRefListDv_BlankBackingRange_SkippedAsWarning()
    {
        _reader.ReadCells(_template, "RLE", Arg.Is<IReadOnlyList<string>>(a => a.Contains("G2")))
            .Returns(new Dictionary<string, ExcelCellStructure>(StringComparer.OrdinalIgnoreCase)
            {
                ["G2"] = new(null, "List", "K1:K2", null),
            });
        _reader.ReadCells(_template, "RLE", Arg.Is<IReadOnlyList<string>>(a => a.Contains("K1:K2")))
            .Returns(new Dictionary<string, ExcelCellStructure>(StringComparer.OrdinalIgnoreCase)
            {
                ["K1"] = new(null, null, null, null),
                ["K2"] = new(null, null, null, null),
            });
        var values = WriteValues(OneSheet("RLE", """{ "address": "G2", "type": "text", "value": "Alpha" }"""));

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeTrue();
        _written!.Single().Cells.Should().BeEmpty();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Warning)
            .Which.Text.Should().Be("'RLE'!G2: target data-validation vocabulary could not be resolved");
    }

    [Theory]
    [InlineData("""{ "address": "G2", "type": "number", "value": 45000 }""", "Date", "'RLE'!G2: numeric value not injected into a date/time cell")]
    [InlineData("""{ "address": "G2", "type": "date", "value": "2025-12-31" }""", "WholeNumber", "'RLE'!G2: date/time value not injected into a numeric cell")]
    [InlineData("""{ "address": "G2", "type": "text", "value": "42" }""", "Decimal", "'RLE'!G2: text value not injected into a numeric/date cell; use type \"number\" or \"date\"")]
    [InlineData("""{ "address": "G2", "type": "text", "value": "2025-12-31" }""", "Date", "'RLE'!G2: text value not injected into a numeric/date cell; use type \"number\" or \"date\"")]
    [InlineData("""{ "address": "G2", "type": "number", "value": 2.5 }""", "WholeNumber", "'RLE'!G2: value '2.5' does not conform to the target data-validation rule")]
    public async Task WrongCategoryOrNonConforming_SkippedAsError(string entry, string dvType, string expectedPrefix)
    {
        TargetDv("RLE", new()
        {
            ["G2"] = new(null, dvType, "0", null, DataValidationOperator: "GreaterThan"),
        });
        var values = WriteValues(OneSheet("RLE", entry));

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeTrue("a skip never fails the task");
        _written!.Single().Cells.Should().BeEmpty();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().StartWith(expectedPrefix);
    }

    [Fact]
    public async Task ConformingNumberAndDate_WrittenNatively()
    {
        TargetDv("RLE", new()
        {
            ["G2"] = new(null, "WholeNumber", "1", null, DataValidationOperator: "Between", DataValidationFormula2: "10"),
            ["H2"] = new(null, "Date", "45658", null, DataValidationOperator: "Between", DataValidationFormula2: "46022"),
        });
        var values = WriteValues(OneSheet("RLE",
            """{ "address": "G2", "type": "number", "value": 7 }""",
            """{ "address": "H2", "type": "date", "value": "2025-12-31" }"""));

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeTrue();
        _written!.Single().Cells.Should().Equal(
            new CellWriteEntry(2, "G", "7", 7d),
            new CellWriteEntry(2, "H", "2025-12-31", new DateTime(2025, 12, 31)));
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Info);
    }

    [Fact]
    public async Task Empty_ClearsAValidatedCell_WithoutAnyCheck()
    {
        TargetDv("RLE", new()
        {
            ["G2"] = new(null, "WholeNumber", "1", null, DataValidationOperator: "Between", DataValidationFormula2: "10"),
        });
        var values = WriteValues(OneSheet("RLE", """{ "address": "G2", "type": "empty", "value": null }"""));

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeTrue();
        _written!.Single().Cells.Should().Equal(new CellWriteEntry(2, "G", "", null));
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Info);
    }

    [Fact]
    public async Task AllEntriesOfASheetSkipped_SheetStillGetsAnEmptyBatch()
    {
        TargetDv("General Data", new() { ["G2"] = new(null, "List", "\"Yes,No\"", null) });
        var values = WriteValues("""
            { "sheets": [
                { "sheetName": "RLE",          "entries": [ { "address": "G2", "type": "text", "value": "x" } ] },
                { "sheetName": "General Data", "entries": [ { "address": "G2", "type": "text", "value": "Maybe" } ] } ] }
            """);

        var result = await Run(Ctx(values, _template));

        result.Succeeded.Should().BeTrue();
        _written!.Select(b => (b.SheetName, b.Cells.Count)).Should().Equal(("RLE", 1), ("General Data", 0));
        result.Messages.Single(m => m.Severity == MessageSeverity.Info).Text.Should().StartWith("Injected 1 cell(s) into 2 sheet(s)");
    }

    // ── Cancellation ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Cancellation_Propagates()
    {
        var values = WriteValues(OneSheet("RLE", """{ "address": "G2", "type": "number", "value": 1 }"""));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => Run(Ctx(values, _template), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        _writer.ReceivedCalls().Should().BeEmpty();
    }
}
