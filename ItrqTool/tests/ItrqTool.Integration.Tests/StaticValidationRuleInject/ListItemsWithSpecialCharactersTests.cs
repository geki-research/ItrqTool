using System.IO;
using System.Text.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Infrastructure.Excel;
using ItrqTool.Tasks;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.StaticValidationRuleInject;

/// <summary>Items with a "$", "!" or brackets are items, not a reference to a sheet.</summary>
public sealed class ListItemsWithSpecialCharactersTests
{
    [Theory]
    [InlineData("US$", "EUR")]
    [InlineData("Yes", "Stop!")]
    [InlineData("Yes (all)", "No")]
    public Task AreWrittenAsItems(string first, string second) => InTempDir(async dir =>
    {
        var target = Path.Combine(dir, "target.xlsx");
        using (var wb = new XLWorkbook())
        {
            wb.AddWorksheet("S").Cell("A1").Value = "x";
            wb.SaveAs(target);
        }
        var rules = Path.Combine(dir, "rules.json");
        await File.WriteAllTextAsync(rules, JsonSerializer.Serialize(new
        {
            sheets = new[] { new { sheetName = "S", rules = new[] { new { address = "G2", rule = new { type = "list", values = new[] { first, second } } } } } },
        }));
        var output = Path.Combine(dir, "out.xlsx");

        var result = await new StaticValidationRuleInjectTask(Reader(), new ClosedXmlTemplateWriter(), NullLogger<StaticValidationRuleInjectTask>.Instance)
            .ExecuteAsync(new TaskExecutionContext("i", new Dictionary<string, string> { ["targetTemplate"] = target },
                new Dictionary<string, string> { ["output"] = output }, NullLogger.Instance, dir)
            { Parameters = new Dictionary<string, string> { ["validationRulesFullFilename"] = rules } }, CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        using var written = new XLWorkbook(output);
        written.Worksheet("S").Cell("G2").GetDataValidation().Value.Should().Be($"\"{first},{second}\"");
        return 0;
    });
}
