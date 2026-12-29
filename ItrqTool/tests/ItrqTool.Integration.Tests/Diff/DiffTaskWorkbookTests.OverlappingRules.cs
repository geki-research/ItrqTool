using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Integration.Tests.ValidationTasks;
using ItrqTool.Tasks;

namespace ItrqTool.Integration.Tests.Diff;

/// <summary>A question cell with two data-validation rules: a warning in the messages and in the report.</summary>
public sealed partial class DiffTaskWorkbookTests
{
    [Theory]
    [InlineData("clq", "D5")]
    [InlineData("rlq", "F4")]
    [InlineData("gd", null)]
    public async Task CellWithTwoRules_IsAWarning_InMessagesAndReport(string diff, string? cell)
    {
        var (layout, sheet) = diff switch
        {
            "clq" => (ClqLayout, (Action<IXLWorksheet>)ClqSheet),
            "rlq" => (RlqLayout, ws =>
            {
                ws.Cell("C3").Value = "Security";
                RlqRow(ws, 4, "1", "How many external companies have access?");
            }),
            _ => (GdLayout, ws => GdSheet(ws, leftoverRule: false)),
        };
        cell ??= "D5";
        _afterSaving = path =>
        {
            foreach (var range in new[] { cell, "D900" })
            {
                TaskProbe.AddRule(path, "Q", range, "first,1");
                TaskProbe.AddRule(path, "Q", range, "second,2");
            }
        };

        var run = await Run(diff, layout, layout, sheet, sheet);

        var warnings = run.Result.Messages
            .Where(m => m.Severity == MessageSeverity.Warning && m.Text.Contains("two data-validation rules")).Select(m => m.Text).ToList();
        warnings.Should().OnlyContain(w => w.Contains($"'Q'!{cell}:"), "row 900 is outside the sections");
        warnings.Should().Contain(w => w.StartsWith("Previous workbook (previous.xlsx), ")).And.Contain(w => w.StartsWith("Current workbook (current.xlsx), "));
        (run.Questions?.Notices ?? run.GeneralData!.Notices)!.Should().Contain(warnings);
    }

    [Fact]
    public async Task CellRange_CellWithTwoRules_IsAWarning_InMessagesAndReport()
    {
        _afterSaving = path =>
        {
            TaskProbe.AddRule(path, "Q", "C5:C6", "<first>,1");
            TaskProbe.AddRule(path, "Q", "C5:C6", "second,2");
        };
        var (one, two) = (Book("one.xlsx", ws => ws.Cell("C5").Value = "x"), Book("two.xlsx", ws => ws.Cell("C5").Value = "x"));
        var writer = new CellRangeCapture();

        var result = await new CellRangeDiffTask(Reader(), writer, NullLogger<CellRangeDiffTask>.Instance).ExecuteAsync(Context(new()
        {
            ["file1Path"] = one, ["file2Path"] = two, ["sheet1Name"] = "Q", ["sheet2Name"] = "Q", ["ranges"] = "B2:D9",
            ["compareScope"] = "ValueAndDvCf",
        }), CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
        var warnings = result.Messages.Where(m => m.Severity == MessageSeverity.Warning).Select(m => m.Text).ToList();
        warnings.Should().HaveCount(2).And.OnlyContain(w => w.Contains("'Q'!C5:C6: two data-validation rules."));
        writer.Data!.Notices.Should().Equal(warnings);
        var html = await File.ReadAllTextAsync(Path.Combine(_dir, "report.html"));
        html.Should().Contain("<ul class=\"notices\"><li>File 1 (one.xlsx), ").And.Contain("&lt;first&gt; | 1");
    }
}
