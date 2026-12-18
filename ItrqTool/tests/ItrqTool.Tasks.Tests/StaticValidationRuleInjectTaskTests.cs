using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Tasks;

namespace ItrqTool.Tasks.Tests;

public sealed class StaticValidationRuleInjectTaskTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "ItrqTool-staticvalidationruleinject-task-tests", Guid.NewGuid().ToString("N"));

    private readonly string _template;
    private readonly IExcelStructureReader _reader = Substitute.For<IExcelStructureReader>();
    private readonly IExcelTemplateWriter _writer = Substitute.For<IExcelTemplateWriter>();
    private IReadOnlyList<SheetRuleBatch>? _written;

    public StaticValidationRuleInjectTaskTests()
    {
        Directory.CreateDirectory(_dir);
        _template = Path.Combine(_dir, "template.xlsx");
        File.WriteAllText(_template, "stub — the reader and writer are substitutes");
        _reader.GetWorksheetNames(_template).Returns(["RLE", "General Data", "Lists"]);
        _reader.ReadCells(_template, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>())
            .Returns(new Dictionary<string, ExcelCellStructure>(StringComparer.OrdinalIgnoreCase));
        _writer.When(w => w.ApplyValidationRules(Arg.Any<string>(), Arg.Any<IReadOnlyList<SheetRuleBatch>>(), Arg.Any<string>()))
            .Do(ci => _written = ci.ArgAt<IReadOnlyList<SheetRuleBatch>>(1));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Output => Path.Combine(_dir, "output.xlsx");

    private string WriteRules(string json)
    {
        var path = Path.Combine(_dir, "rules.json");
        File.WriteAllText(path, json);
        return path;
    }

    private static string OneSheet(string sheetName, params string[] items)
        => $$"""{ "sheets": [ { "sheetName": "{{sheetName}}", "rules": [ {{string.Join(", ", items)}} ] } ] }""";

    private TaskExecutionContext Ctx(string? rulesPath, string? templatePath = null)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (rulesPath is not null) parameters["validationRulesFullFilename"] = rulesPath;
        var inputs = new Dictionary<string, string>();
        if (templatePath is not null) inputs["targetTemplate"] = templatePath;
        return new TaskExecutionContext(
            TaskId: "svri",
            InputPaths: inputs,
            OutputPaths: new Dictionary<string, string> { ["output"] = Output },
            Logger: NullLogger.Instance,
            WorkingDirectory: _dir)
        { Parameters = parameters };
    }

    private Task<TaskResult> Run(TaskExecutionContext ctx, CancellationToken ct = default)
        => new StaticValidationRuleInjectTask(_reader, _writer, NullLogger<StaticValidationRuleInjectTask>.Instance)
            .ExecuteAsync(ctx, ct);

    // The template's cells for the rule ranges of one sheet (the range read).
    private void TemplateCells(string sheet, Dictionary<string, ExcelCellStructure> cells)
        => _reader.ReadCells(_template, sheet, Arg.Is<IReadOnlyList<string>>(a => !a.Any(x => x.Contains('!'))))
            .Returns(new Dictionary<string, ExcelCellStructure>(cells, StringComparer.OrdinalIgnoreCase));

    private static ExcelCellStructure Value(string text, object? native = null) => new(text, null, null, null, NativeValue: native ?? text);

    private static ExcelCellStructure Rule(string type, string formula) => new(null, type, formula, null);

    // ── Success ───────────────────────────────────────────────────────────────

    [Fact]
    public void Contract_TaskType()
        => new StaticValidationRuleInjectTask(_reader, _writer, NullLogger<StaticValidationRuleInjectTask>.Instance)
            .TaskType.Should().Be("StaticValidationRuleInject");

    [Fact]
    public async Task TwoSheets_ExactRuleBatchesWritten_InOneCall()
    {
        TemplateCells("RLE", new() { ["K7"] = Rule("List", "\"Old\"") });
        var rules = WriteRules("""
            { "sheets": [
                { "sheetName": "RLE", "rules": [
                    { "address": "G2:G4", "rule": { "type": "list", "values": ["Yes", "No"] } },
                    { "address": "H2", "rule": { "type": "wholeNumber", "operator": "between", "min": 1, "max": 10 } },
                    { "address": "K7", "rule": null } ] },
                { "sheetName": "General Data", "rules": [
                    { "address": "H5", "rule": { "type": "date", "operator": "greaterThan", "min": "2025-01-01" } } ] } ] }
            """);

        var result = await Run(Ctx(rules, _template));

        result.Succeeded.Should().BeTrue();
        _writer.Received(1).ApplyValidationRules(_template, Arg.Any<IReadOnlyList<SheetRuleBatch>>(), Output);
        _written!.Select(b => b.SheetName).Should().Equal("RLE", "General Data");
        _written[0].Rules.Should().Equal(
            new DvWriteEntry("G2:G4", new DvRuleSpec("List", null, "\"Yes,No\"", null)),
            new DvWriteEntry("H2", new DvRuleSpec("WholeNumber", "Between", "1", "10")),
            new DvWriteEntry("K7", null));
        _written[1].Rules.Should().Equal(
            new DvWriteEntry("H5", new DvRuleSpec("Date", "GreaterThan", "45658", null)));
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Set 3 data-validation rule(s) and cleared 1 in 2 sheet(s) ('RLE', 'General Data') from 'rules.json'.");
    }

    [Fact]
    public async Task RelativeRulesPath_ResolvesAgainstAppBaseDirectory()
    {
        var relDir = Path.Combine("svri-task-tests", Guid.NewGuid().ToString("N"));
        var absDir = Path.Combine(AppContext.BaseDirectory, relDir);
        Directory.CreateDirectory(absDir);
        try
        {
            File.WriteAllText(Path.Combine(absDir, "rules.json"), OneSheet("RLE", """{ "address": "G2", "rule": { "type": "list", "values": ["A"] } }"""));

            var result = await Run(Ctx(Path.Combine(relDir, "rules.json"), _template));

            result.Succeeded.Should().BeTrue();
            _written!.Should().ContainSingle();
        }
        finally { Directory.Delete(absDir, recursive: true); }
    }

    // ── Failures before any write ─────────────────────────────────────────────

    [Fact]
    public async Task MissingParameter_Fails()
    {
        var result = await Run(Ctx(rulesPath: null, _template));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Required parameter(s) missing or empty: validationRulesFullFilename.");
        _reader.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task MissingInput_Fails()
    {
        var result = await Run(Ctx(WriteRules("{}"), templatePath: null));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be("Required input missing or empty: targetTemplate.");
    }

    [Fact]
    public async Task MissingFiles_AllListedInOneError()
    {
        var result = await Run(Ctx(Path.Combine(_dir, "nope.json"), Path.Combine(_dir, "nope.xlsx")));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should()
            .StartWith("File(s) not found: ").And.Contain("nope.json").And.Contain("nope.xlsx");
    }

    [Fact]
    public async Task ParseErrors_EachAnError_WorkbookNeverOpened()
    {
        var rules = WriteRules(OneSheet("RLE",
            """{ "address": "G2", "rule": { "type": "anyValue" } }""",
            """{ "address": "G2", "rule": null }"""));

        var result = await Run(Ctx(rules, _template));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().HaveCount(2).And.OnlyContain(m => m.Severity == MessageSeverity.Error);
        _reader.ReceivedCalls().Should().BeEmpty();
        _writer.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task MissingSheetAndMissingSourceSheet_ListedTogether_NothingReadOrWritten()
    {
        var rules = WriteRules("""
            { "sheets": [
                { "sheetName": "RLE", "rules": [
                    { "address": "G2", "rule": { "type": "list", "source": "'Gone Lists'!$A$1:$A$5" } },
                    { "address": "G3", "rule": { "type": "list", "source": "Lists!$A$1:$A$5" } } ] },
                { "sheetName": "Missing", "rules": [ { "address": "A1", "rule": null } ] } ] }
            """);

        var result = await Run(Ctx(rules, _template));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be(
            "Worksheet(s) not found in the target template: 'Missing'. " +
            "'RLE'!G2: list source ''Gone Lists'!$A$1:$A$5' names worksheet 'Gone Lists', which is not in the target template. " +
            "Available: 'RLE', 'General Data', 'Lists'.");
        _reader.DidNotReceive().ReadCells(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>());
        _writer.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task UnreadableTemplate_Fails_WithTheReaderMessage()
    {
        _reader.GetWorksheetNames(_template).Throws(new IOException("file is locked"));
        var rules = WriteRules(OneSheet("RLE", """{ "address": "G2", "rule": null }"""));

        var result = await Run(Ctx(rules, _template));

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle().Which.Text.Should().Be("file is locked");
    }

    // ── Clears ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Clear_WithoutAnyRuleInTheRange_IsAWarning_AndStillWritten()
    {
        TemplateCells("RLE", new() { ["K7"] = Value("x") });
        var rules = WriteRules(OneSheet("RLE", """{ "address": "K7:K8", "rule": null }"""));

        var result = await Run(Ctx(rules, _template));

        result.Succeeded.Should().BeTrue();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Warning)
            .Which.Text.Should().Be("'RLE'!K7:K8: no data-validation rule to clear");
        _written!.Single().Rules.Should().Equal(new DvWriteEntry("K7:K8", null));
    }

    [Fact]
    public async Task Clear_WithARuleOnOneCell_NoWarning_ValuesNotChecked()
    {
        TemplateCells("RLE", new() { ["K7"] = new("anything", "List", "\"A\"", null), ["K8"] = Value("other") });
        var rules = WriteRules(OneSheet("RLE", """{ "address": "K7:K8", "rule": null }"""));

        var result = await Run(Ctx(rules, _template));

        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Info);
    }

    // ── Existing values ───────────────────────────────────────────────────────

    [Fact]
    public async Task ExistingValues_ConformingSilent_NonConformingWarned_AndKept()
    {
        TemplateCells("RLE", new()
        {
            ["G2"] = Value("Yes"),
            ["G3"] = Value("Maybe"),
            ["G4"] = Value(""),
            ["H2"] = Value("5", 5d),
            ["H3"] = Value("50", 50d),
        });
        var rules = WriteRules(OneSheet("RLE",
            """{ "address": "G2:G4", "rule": { "type": "list", "values": ["Yes", "No"] } }""",
            """{ "address": "H2:H3", "rule": { "type": "wholeNumber", "operator": "between", "min": 1, "max": 10 } }"""));

        var result = await Run(Ctx(rules, _template));

        result.Succeeded.Should().BeTrue();
        result.Messages.Where(m => m.Severity == MessageSeverity.Warning).Select(m => m.Text).Should().Equal(
            "'RLE'!G3: existing value 'Maybe' does not conform to the new data-validation rule (List: Yes | No); value kept",
            "'RLE'!H3: existing value '50' does not conform to the new data-validation rule (Whole number, between, 1 and 10); value kept");
        _written!.Single().Rules.Should().HaveCount(2);
    }

    [Fact]
    public async Task ExistingValues_MoreThan20Violations_AreCappedAndSummarised()
    {
        var cells = Enumerable.Range(2, 25).ToDictionary(r => $"G{r}", _ => Value("Maybe"));
        TemplateCells("RLE", cells);
        var rules = WriteRules(OneSheet("RLE", """{ "address": "G2:G26", "rule": { "type": "list", "values": ["Yes"] } }"""));

        var result = await Run(Ctx(rules, _template));

        var warnings = result.Messages.Where(m => m.Severity == MessageSeverity.Warning).ToList();
        warnings.Should().HaveCount(21);
        warnings.Take(20).Should().OnlyContain(m => m.Text.Contains("existing value 'Maybe'"));
        warnings[^1].Text.Should().Be(
            "'RLE'!G2:G26: … and 5 more cell(s) whose existing value does not conform to the new data-validation rule (all are in the log)");
    }

    [Fact]
    public async Task RangeRefSource_IsResolvedFromTheTemplate_AndUsedForTheCheck()
    {
        TemplateCells("RLE", new() { ["G2"] = Value("Alpha"), ["G3"] = Value("Gamma") });
        _reader.ReadCells(_template, "Lists", Arg.Is<IReadOnlyList<string>>(a => a.Contains("A1:A2")))
            .Returns(new Dictionary<string, ExcelCellStructure>(StringComparer.OrdinalIgnoreCase)
            {
                ["A1"] = Value("Alpha"),
                ["A2"] = Value("Beta"),
            });
        var rules = WriteRules(OneSheet("RLE", """{ "address": "G2:G3", "rule": { "type": "list", "source": "Lists!$A$1:$A$2" } }"""));

        var result = await Run(Ctx(rules, _template));

        result.Succeeded.Should().BeTrue();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Warning)
            .Which.Text.Should().StartWith("'RLE'!G3: existing value 'Gamma' does not conform");
    }

    [Fact]
    public async Task SourceResolvingToNoValues_IsAWarning_RuleStillWritten()
    {
        TemplateCells("RLE", new() { ["G2"] = Value("Alpha") });
        _reader.ResolveDefinedNameValues(_template, "RLE", "AnswerList").Returns((IReadOnlyList<string>?)null);
        var rules = WriteRules(OneSheet("RLE", """{ "address": "G2", "rule": { "type": "list", "source": "AnswerList" } }"""));

        var result = await Run(Ctx(rules, _template));

        result.Succeeded.Should().BeTrue();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Warning)
            .Which.Text.Should().Be(
                "'RLE'!G2: list source 'AnswerList' resolves to no values in the target template; the rule is written, but no value can be checked against it");
        _written!.Single().Rules.Should().Equal(new DvWriteEntry("G2", new DvRuleSpec("List", null, "AnswerList", null)));
    }

    // ── Cancellation ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Cancellation_Propagates()
    {
        var rules = WriteRules(OneSheet("RLE", """{ "address": "G2", "rule": null }"""));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => Run(Ctx(rules, _template), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        _writer.ReceivedCalls().Should().BeEmpty();
    }
}
