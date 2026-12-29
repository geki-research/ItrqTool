using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Infrastructure.Excel;
using ItrqTool.Tasks;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests;

/// <summary>G2:G4 is merged: only G2 can be seen and filled. A value for G3 or G4 is not written and not counted.</summary>
public sealed class HiddenMergedCellTests
{
    private static async Task<(TaskResult Result, IXLWorksheet Output)> Run(
        string dir, string input, IWorkflowTask task, Dictionary<string, string> parameters, Action<IXLWorksheet>? source = null)
    {
        string Book(string name, Action<IXLWorksheet>? fill)
        {
            using var wb = new XLWorkbook();
            var ws = wb.AddWorksheet("S");
            ws.Cell("A1").Value = "x";
            fill?.Invoke(ws);
            wb.SaveAs(Path.Combine(dir, name));
            return Path.Combine(dir, name);
        }
        var inputs = new Dictionary<string, string> { ["targetTemplate"] = Book("target.xlsx", ws => { ws.Range("G2:G4").Merge(); ws.Range("J2:J4").Merge(); ws.Range("K3:K4").Merge(); }) };
        if (source is not null) inputs[input] = Book("source.xlsx", source);
        var output = Path.Combine(dir, "out.xlsx");
        var result = await task.ExecuteAsync(new TaskExecutionContext("i", inputs,
            new Dictionary<string, string> { ["output"] = output }, NullLogger.Instance, dir)
        { Parameters = parameters }, CancellationToken.None);
        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        return (result, new XLWorkbook(output).Worksheet("S"));
    }

    private static IEnumerable<string> Warnings(TaskResult result)
        => result.Messages.Where(m => m.Severity != MessageSeverity.Info).Select(m => m.Text);

    [Fact]
    public Task StaticValueInject_WritesTheFirstCell_AndWarnsAboutTheHiddenOnes() => InTempDir(async dir =>
    {
        var values = Path.Combine(dir, "v.json");
        await File.WriteAllTextAsync(values, """
            { "sheets": [ { "sheetName": "S", "entries": [
              { "address": "G2", "type": "number", "value": 1 },
              { "address": "G3", "type": "number", "value": 42 },
              { "address": "G4", "type": "empty", "value": null },
              { "address": "H3", "type": "text", "value": "next column" } ] } ] }
            """);

        var (result, output) = await Run(dir, "", new StaticValueInjectTask(Reader(), new ClosedXmlTemplateWriter(),
            NullLogger<StaticValueInjectTask>.Instance), new() { ["valuesFullFilename"] = values });

        Warnings(result).Should().Equal(
            "'S'!G3: not written, because the merged area G2:G4 hides this cell; use G2.",
            "'S'!G4: not written, because the merged area G2:G4 hides this cell; use G2.");
        result.Messages.Should().Contain(m => m.Text.StartsWith("Injected 2 cell(s)"));
        output.Cell("G2").GetDouble().Should().Be(1);
        output.Cell("G3").IsEmpty().Should().BeTrue();
        output.Cell("H3").GetString().Should().Be("next column");
        return 0;
    });

    [Fact]
    public Task CellRangeInject_ShiftedColumn_WarnsOnlyAboutValues() => InTempDir(async dir =>
    {
        var (result, output) = await Run(dir, "source", new CellRangeInjectTask(Reader(), new ClosedXmlTemplateWriter(),
                NullLogger<CellRangeInjectTask>.Instance),
            new() { ["sourceSheetName"] = "S", ["targetSheetName"] = "S", ["mappings"] = "B2:B4->G2:G4" },
            ws => { ws.Cell("B2").Value = "a"; ws.Cell("B3").Value = "b"; });   // B4 is blank: nothing is lost

        Warnings(result).Should().Equal("'S'!G3: not written, because the merged area G2:G4 hides this cell; use G2.");
        output.Cell("G2").GetString().Should().Be("a");
        output.Cell("G3").IsEmpty().Should().BeTrue();
        return 0;
    });

    [Theory]
    [InlineData("G3", "'S'!G3: the data-validation rule has no effect, because the merged area G2:G4 hides this cell; use G2.")]
    [InlineData("G3:G4", "'S'!G3:G4: the data-validation rule has no effect, because the merged area G2:G4 hides these cells; use G2.")]
    [InlineData("J4:K4", "'S'!J4:K4: the data-validation rule has no effect, because the merged areas J2:J4, K3:K4 hide these cells; use J2, K3.")]
    [InlineData("G2:G4", null)]
    [InlineData("G4:G5", null)]
    public Task StaticValidationRuleInject_WarnsWhenOnlyHiddenCellsGetTheRule(string address, string? warning) => InTempDir(async dir =>
    {
        var rules = Path.Combine(dir, "r.json");
        await File.WriteAllTextAsync(rules,
            """{ "sheets": [ { "sheetName": "S", "rules": [ { "address": "@", "rule": { "type": "list", "values": ["a", "b"] } } ] } ] }""".Replace("@", address));

        var (result, _) = await Run(dir, "", new StaticValidationRuleInjectTask(Reader(), new ClosedXmlTemplateWriter(),
            NullLogger<StaticValidationRuleInjectTask>.Instance), new() { ["validationRulesFullFilename"] = rules });

        Warnings(result).Should().Equal(warning is null ? [] : new[] { warning });
        return 0;
    });
}
