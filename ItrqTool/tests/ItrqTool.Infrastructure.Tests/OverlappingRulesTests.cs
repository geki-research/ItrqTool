using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FluentAssertions;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure.Excel;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ItrqTool.Infrastructure.Tests;

/// <summary>
/// Cells with two data-validation rules: Excel enforces the one that comes first in the file, so a saved copy must keep
/// that one, and hold no rule without a range (sqref="" is invalid).
/// </summary>
public sealed class OverlappingRulesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("itrq-overlap-").FullName;
    private string Template => Path.Combine(_dir, "t.xlsx");
    private string Output => Path.Combine(_dir, "o.xlsx");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // ClosedXML cannot create overlapping rules, so they are written directly.
    private void WriteTemplate(params (string Ranges, string Formula)[] rules)
    {
        using (var wb = new XLWorkbook())
        {
            wb.AddWorksheet("S").Cell("Z1").Value = "x";
            wb.SaveAs(Template);
        }
        using var doc = SpreadsheetDocument.Open(Template, isEditable: true);
        var ws = doc.WorkbookPart!.WorksheetParts.Single().Worksheet;
        ws.InsertAfter(new DataValidations(rules.Select(r => new DataValidation
        {
            Type = r.Formula.StartsWith('"') ? DataValidationValues.List : DataValidationValues.Custom,
            AllowBlank = true,
            SequenceOfReferences = new ListValue<StringValue>(r.Ranges.Split(' ').Select(x => new StringValue(x))),
            Formula1 = new Formula1(r.Formula),
        })), ws.Elements<SheetData>().Single());
        ws.Save();
    }

    private IReadOnlyList<OverlappingRule> Save(params CellWriteEntry[] cells)
        => new ClosedXmlTemplateWriter().Populate(Template, "S", cells.Length > 0 ? cells : [new CellWriteEntry(1, "A", "v")], Output);

    private static List<(string Ranges, string? Formula)> Rules(string path)
    {
        using var doc = SpreadsheetDocument.Open(path, isEditable: false);
        return doc.WorkbookPart!.WorksheetParts.SelectMany(p => p.Worksheet.Descendants<DataValidation>())
            .Select(d => (d.SequenceOfReferences?.InnerText ?? "", d.Formula1?.Text)).ToList();
    }

    private static ExcelCellStructure Cell(string path, string address)
        => new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance)
            .ReadCells(path, "S", [address])[address];

    [Fact]
    public void TwoRulesOnOneCell_TheFirstIsKept_AndBothAreReturned()
    {
        WriteTemplate(("C5", "\"x,y\""), ("C5", "\"x, y\""));

        var overlapping = Save();

        Rules(Output).Should().Equal(("C5:C5", "\"x,y\""));
        overlapping.Should().Equal(new OverlappingRule("S", "C5",
            new DvRuleSpec("List", null, "\"x,y\"", null), new DvRuleSpec("List", null, "\"x, y\"", null)));
    }

    [Fact]
    public void SmallRuleBeforeALargeOne_KeepsItsCells()
    {
        WriteTemplate(("B3:C4", "\"small\""), ("A1:D10", "\"large\""));

        Save().Should().ContainSingle().Which.Range.Should().Be("B3:C4");

        foreach (var a in new[] { "B3", "C4" }) Cell(Output, a).DataValidationFormula.Should().Be("\"small\"");
        foreach (var a in new[] { "A1", "B2", "A3", "D4", "B5", "D10" }) Cell(Output, a).DataValidationFormula.Should().Be("\"large\"");
        Rules(Output).Should().HaveCount(2).And.NotContain(r => r.Ranges == "");
    }

    [Fact]
    public void SmallRuleAfterALargeOne_NeverApplied_IsDropped()
    {
        WriteTemplate(("A1:D10", "\"large\""), ("B3:C4", "\"small\""));

        Save().Should().ContainSingle().Which.Ignored.Formula.Should().Be("\"small\"");

        Rules(Output).Should().Equal(("A1:D10", "\"large\""));
    }

    [Fact]
    public void ThreeRules_OnlyTheEnforcedOneIsNamedForEachCell()
    {
        WriteTemplate(("A1", "\"1\""), ("A1:A2", "\"2\""), ("A1:A3", "\"3\""));

        Save().Select(o => (o.Range, o.Enforced.Formula, o.Ignored.Formula)).Should().BeEquivalentTo(new[]
        {
            ("A1", "\"1\"", "\"2\""), ("A1", "\"1\"", "\"3\""), ("A2", "\"2\"", "\"3\""),
        });
        Rules(Output).Should().BeEquivalentTo(new[] { ("A1:A1", "\"1\""), ("A2:A2", "\"2\""), ("A3:A3", "\"3\"") });
    }

    // K1 checks A1, so K3 checks A3 and M1 checks C1. Each piece says so for its own first cell.
    [Fact]
    public void RuleWithSeveralRanges_CutAtItsTop_StillChecksTheSameCells()
    {
        WriteTemplate(("K1:K2", "\"x\""), ("K1:K10 M1:M10", "A1>$B$1"));

        Save();

        Rules(Output).Should().BeEquivalentTo(new[] { ("K1:K2", "\"x\""), ("K3:K10", "A3>$B$1"), ("M1:M10", "C1>$B$1") });
    }

    [Fact]
    public void RuleCutInTheMiddle_StillChecksTheSameCells()
    {
        WriteTemplate(("K4:K5", "\"x\""), ("K1:K10", "A1>$B$1"));

        Save();

        Rules(Output).Should().BeEquivalentTo(new[] { ("K4:K5", "\"x\""), ("K1:K3", "A1>$B$1"), ("K6:K10", "A6>$B$1") });
    }

    [Fact]
    public void RuleCutAtItsTop_HasItsReferencesMoved()
    {
        WriteTemplate(("K1:K2", "\"x\""), ("K1:K10", "A1>$B$1"));

        Save();

        Rules(Output).Should().Equal(("K1:K2", "\"x\""), ("K3:K10", "A3>$B$1"));
    }

    [Fact]
    public void TwoEqualRulesOnOneCell_AreNoFinding()
    {
        WriteTemplate(("C5", "\"x,y\""), ("C5:C6", "\"x,y\""));

        Save().Should().BeEmpty();

        Cell(Output, "C5").DataValidationFormula.Should().Be("\"x,y\"");
        Cell(Output, "C6").DataValidationFormula.Should().Be("\"x,y\"");
        Rules(Output).Should().NotContain(r => r.Ranges == "");
    }

    // Only the first one rejects a wrong value; the constraint alone doesn't tell them apart.
    [Fact]
    public void SameConstraintButOtherAlert_TheFirstKeepsItsCellAndItsAlert()
    {
        WriteTemplate(("C5", "\"a,b\""), ("C5:C10", "\"a,b\""));
        using (var doc = SpreadsheetDocument.Open(Template, isEditable: true))
        {
            var ws = doc.WorkbookPart!.WorksheetParts.Single().Worksheet;
            var first = ws.Descendants<DataValidation>().First();
            first.ShowErrorMessage = true;
            first.Error = "Choose a or b.";
            ws.Descendants<DataValidation>().Last().ShowErrorMessage = false;
            ws.Save();
        }

        Save();

        using var saved = SpreadsheetDocument.Open(Output, isEditable: false);
        saved.WorkbookPart!.WorksheetParts.Single().Worksheet.Descendants<DataValidation>()
            .Select(d => (d.SequenceOfReferences!.InnerText, d.ShowErrorMessage?.Value ?? false, d.Error?.Value ?? ""))
            .Should().BeEquivalentTo(new[] { ("C5:C5", true, "Choose a or b."), ("C6:C10", false, "") });
    }

    [Fact]
    public void FormulaThatWouldBecomeTooLong_IsRefusedWithTheRange()
    {
        var formula = "SUM(" + string.Join(",", Enumerable.Repeat("A1", 80)) + ")>0";   // 246 characters
        WriteTemplate(("K1:K100", "\"x\""), ("K1:K200", formula));

        FluentActions.Invoking(() => Save()).Should().Throw<InvalidOperationException>()
            .WithMessage("'S'!K1:K200: this data-validation rule and an earlier one share cells*Remove one of the two rules in Excel.");
        File.Exists(Output).Should().BeFalse();
    }

    [Fact]
    public void Reader_GivesTheCellsOfTheAskedRows_BlankOnesIncluded()
    {
        WriteTemplate(("1:1048576", "\"a\""), ("C1:C1048576", "\"b\""));
        var reader = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);

        reader.ReadOverlappingRuleCells(Template, "S", [(3, 4), (9, 9)]).Keys.Should().BeEquivalentTo("C3", "C4", "C9");
        var row = reader.ReadRows(Template, "S").Should().ContainSingle().Which;
        row.OverlappingRuleCells!.Keys.Should().BeEquivalentTo("C1");
        row.CellsByColumn.Keys.Should().BeEquivalentTo(["Z"], "a blank cell is no content of the row");
    }

    [Fact]
    public void ReplacingARule_LeavesNoRuleWithoutRange()
    {
        WriteTemplate(("A1:A5", "\"x,y\""));

        new ClosedXmlTemplateWriter().ApplyValidationRules(Template,
            [new SheetRuleBatch("S", [new DvWriteEntry("A1:A5", new DvRuleSpec("List", null, "\"p,q\"", null))])], Output);

        Rules(Output).Should().Equal(("A1:A5", "\"p,q\""));
    }

    [Fact]
    public void SettingARuleForACellWithTwo_ReplacesBoth()
    {
        WriteTemplate(("C5", "\"x,y\""), ("C5", "\"x, y\""));

        new ClosedXmlTemplateWriter().ApplyValidationRules(Template,
            [new SheetRuleBatch("S", [new DvWriteEntry("C5", new DvRuleSpec("List", null, "\"new\"", null))])], Output)
            .Should().BeEmpty("the user has just settled it");

        Rules(Output).Should().Equal(("C5:C5", "\"new\""));
    }

    [Fact]
    public void ChecklistWriter_KeepsTheEnforcedRuleToo()
    {
        WriteTemplate(("C5", "\"x,y\""), ("C5", "\"x, y\""));

        new ClosedXmlFeedbackChecklistWriter().Populate([], Template, Output,
                new FeedbackChecklistWriterOptions("S", 2, new Dictionary<ChecklistColumn, string>()))
            .Should().ContainSingle();

        Rules(Output).Should().Equal(("C5:C5", "\"x,y\""));
    }

    // The real templates (gitignored: they must be present in the checkout's templates/ folder).
    [Theory]
    [InlineData("ITRQ_RefYear2025_CustomFormat_Template.xlsx")]
    [InlineData("ITRQ_RefYear2025H2-2026H1_CustomFormat_Template.xlsx")]
    public void AuditorTemplate_EveryCellKeepsTheRuleItHad(string file)
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "ItrqTool.slnx"))) dir = Path.GetDirectoryName(dir)!;
        var template = Path.Combine(dir, "templates", file);
        File.Exists(template).Should().BeTrue($"the auditor template must be present (gitignored): {template}");

        var overlapping = new ClosedXmlTemplateWriter().Populate(
            template, "Gross costs and losses", [new CellWriteEntry(3, "C", "2025")], Output);

        var one = overlapping.Should().ContainSingle().Subject;
        (one.SheetName, one.Range).Should().Be(("Gross costs and losses", "C5"));
        one.Enforced.Formula.Should().Contain("Auf-Jul").And.Contain("Dec-Nov");
        one.Ignored.Formula.Should().Contain("Aug-Jul").And.Contain("Dec-Jan");
        Rules(Output).Should().NotContain(r => r.Ranges == "");

        using var before = new XLWorkbook(template);
        using var after = new XLWorkbook(Output);
        var compared = 0;
        foreach (var sheet in before.Worksheets)
        {
            var other = after.Worksheet(sheet.Name);
            foreach (var cell in sheet.DataValidations.SelectMany(v => v.Ranges).SelectMany(r => r.Cells()).Take(5000))
            {
                Rule(other, cell.Address).Should().Be(Rule(sheet, cell.Address), $"'{sheet.Name}'!{cell.Address}");
                compared++;
            }
        }
        compared.Should().BeGreaterThan(100);

        static string Rule(IXLWorksheet ws, IXLAddress a)
        {
            var v = ws.DataValidations.First(r => r.Ranges.Any(x => x.Contains(ws.Cell(a.RowNumber, a.ColumnNumber))));
            return $"{v.AllowedValues}|{v.Operator}|{v.Value}|{v.MaxValue}|{v.IgnoreBlanks}|{v.InCellDropdown}|{v.ErrorStyle}|" +
                   $"{v.ShowErrorMessage}|{v.ErrorTitle}|{v.ErrorMessage}|{v.ShowInputMessage}|{v.InputTitle}|{v.InputMessage}";
        }
    }
}
