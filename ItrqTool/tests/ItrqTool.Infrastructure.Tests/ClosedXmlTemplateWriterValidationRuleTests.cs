using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Infrastructure.Excel;

namespace ItrqTool.Infrastructure.Tests;

/// <summary>
/// <see cref="ClosedXmlTemplateWriter.ApplyValidationRules"/>: each rule round-trips through the real
/// reader, and a clear or replace on part of a larger existing rule leaves the rest of that rule alone.
/// </summary>
public sealed class ClosedXmlTemplateWriterValidationRuleTests : IDisposable
{
    private const string Sheet = "Data";
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "ItrqTool-dv-writer-tests", Guid.NewGuid().ToString("N"));

    public ClosedXmlTemplateWriterValidationRuleTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Output => Path.Combine(_dir, "out.xlsx");

    // G2:G10 carries one existing list rule; C3 holds a formatted value; A1 a plain value.
    private string Template()
    {
        var path = Path.Combine(_dir, "template.xlsx");
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(Sheet);
        ws.Range("G2:G10").CreateDataValidation().List("\"Old1,Old2\"");
        ws.Cell("C3").Value = 1.5;
        ws.Cell("C3").Style.NumberFormat.Format = "0.00";
        ws.Cell("A1").Value = "keep-me";
        wb.Worksheets.Add("Other");
        wb.SaveAs(path);
        return path;
    }

    private static IReadOnlyDictionary<string, ExcelCellStructure> Read(string path, params string[] ranges)
        => new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance)
            .ReadCells(path, Sheet, ranges);

    private void Apply(string template, params DvWriteEntry[] rules)
        => new ClosedXmlTemplateWriter().ApplyValidationRules(template, [new SheetRuleBatch(Sheet, rules)], Output);

    public static TheoryData<DvRuleSpec> RoundTripRules => new()
    {
        new DvRuleSpec("WholeNumber", "Between", "1", "10"),
        new DvRuleSpec("Decimal", "GreaterThan", "0.5", null),
        new DvRuleSpec("TextLength", "EqualOrLessThan", "20", null),
        new DvRuleSpec("Date", "NotBetween", "45658", "46022"),
        new DvRuleSpec("Time", "LessThan", "0.5", null),
        new DvRuleSpec("List", null, "\"Yes,No,N/A\"", null),
        new DvRuleSpec("List", null, "Other!$A$1:$A$5", null),
        new DvRuleSpec("Custom", null, "LEN(B2)>3", null),
    };

    [Theory]
    [MemberData(nameof(RoundTripRules))]
    public void EachRule_RoundTripsThroughTheReader(DvRuleSpec rule)
    {
        Apply(Template(), new DvWriteEntry("B2", rule));

        var cell = Read(Output, "B2")["B2"];
        cell.DataValidationType.Should().Be(rule.Type);
        cell.DataValidationOperator.Should().Be(rule.Operator);
        cell.DataValidationFormula.Should().Be(rule.Formula);
        cell.DataValidationFormula2.Should().Be(rule.Formula2);
    }

    [Fact]
    public void WrittenRule_HasExcelDefaults()
    {
        Apply(Template(), new DvWriteEntry("B2", new DvRuleSpec("List", null, "\"Yes,No\"", null)));

        using var wb = new XLWorkbook(Output);
        var dv = wb.Worksheet(Sheet).Cell("B2").GetDataValidation();
        dv.IgnoreBlanks.Should().BeTrue();
        dv.InCellDropdown.Should().BeTrue();
        dv.ShowErrorMessage.Should().BeTrue();
        dv.ErrorStyle.Should().Be(XLErrorStyle.Stop);
        dv.ShowInputMessage.Should().BeFalse();
    }

    [Fact]
    public void ClearOneCell_OfALargerRule_OtherCellsKeepTheRule()
    {
        Apply(Template(), new DvWriteEntry("G5", null));

        var cells = Read(Output, "G2:G10");
        cells["G5"].DataValidationType.Should().BeNull("G5 was cleared");
        foreach (var addr in new[] { "G2", "G3", "G4", "G6", "G7", "G8", "G9", "G10" })
        {
            cells[addr].DataValidationType.Should().Be("List", $"{addr} keeps the old rule");
            cells[addr].DataValidationFormula.Should().Be("\"Old1,Old2\"");
        }
    }

    [Fact]
    public void ReplaceSubRange_OfALargerRule_OnlyThatRangeChanges()
    {
        Apply(Template(), new DvWriteEntry("G4:G6", new DvRuleSpec("WholeNumber", "Between", "1", "10")));

        var cells = Read(Output, "G2:G10");
        foreach (var addr in new[] { "G4", "G5", "G6" })
            cells[addr].DataValidationType.Should().Be("WholeNumber", $"{addr} gets the new rule");
        foreach (var addr in new[] { "G2", "G3", "G7", "G8", "G9", "G10" })
            cells[addr].DataValidationFormula.Should().Be("\"Old1,Old2\"", $"{addr} keeps the old rule");
    }

    [Fact]
    public void ClearWholeRule_RemovesIt()
    {
        Apply(Template(), new DvWriteEntry("G2:G10", null));

        Read(Output, "G2:G10").Values.Should().OnlyContain(c => c.DataValidationType == null);
    }

    [Fact]
    public void ValuesAndFormats_AreUntouched()
    {
        Apply(Template(), new DvWriteEntry("C3", new DvRuleSpec("Decimal", "GreaterThan", "0", null)));

        using var wb = new XLWorkbook(Output);
        var ws = wb.Worksheet(Sheet);
        ws.Cell("C3").GetValue<double>().Should().Be(1.5);
        ws.Cell("C3").Style.NumberFormat.Format.Should().Be("0.00");
        ws.Cell("A1").GetString().Should().Be("keep-me");
    }

    [Fact]
    public void MissingSheets_ThrowNamingAll_NoOutput()
    {
        var act = () => new ClosedXmlTemplateWriter().ApplyValidationRules(Template(),
            [
                new SheetRuleBatch("Nope1", [new DvWriteEntry("A1", null)]),
                new SheetRuleBatch("Nope2", [new DvWriteEntry("A1", null)]),
            ],
            Output);

        act.Should().Throw<ArgumentException>()
           .Where(e => e.Message.Contains("'Nope1'") && e.Message.Contains("'Nope2'"));
        File.Exists(Output).Should().BeFalse();
    }

    [Theory]
    [InlineData("AnyValue", null)]
    [InlineData("list", null)]
    [InlineData("WholeNumber", "between")]
    public void UnknownTypeOrOperator_Throws(string type, string? op)
    {
        var act = () => Apply(Template(), new DvWriteEntry("B2", new DvRuleSpec(type, op, "1", null)));
        act.Should().Throw<ArgumentException>();
    }
}
