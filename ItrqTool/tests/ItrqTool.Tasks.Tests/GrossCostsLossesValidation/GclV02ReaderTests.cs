using FluentAssertions;
using NSubstitute;
using ItrqTool.Domain;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using Xunit;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;
using V02 = ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclV02TestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

public sealed class GclV02ReaderTests
{
    private static IExcelStructureReader Reader(Dictionary<string, ExcelCellStructure> cells)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadCells("wb.xlsx", Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(cells);
        reader.ReadRows("wb.xlsx", Sheet).Returns([]);
        return reader;
    }

    private static Dictionary<string, ExcelCellStructure> Cells() => new()
    {
        ["B3"] = Text("Reference year"), ["B4"] = Text("Year type"), ["B5"] = Text("Reference period"),
        ["B6"] = Text("Comments"), ["D7"] = Text("Total"),
        ["E7"] = Number(12), ["F7"] = Number(3), ["G7"] = Number(99),
        ["B10"] = Number(1), ["F10"] = Number(12), ["G10"] = Number(3),
        ["B11"] = Number(2), ["E11"] = Text("CA-7"),
        ["B12"] = Number(3), ["H12"] = Text("code"),
        ["B13"] = Number(4), ["I13"] = Text(V02.Lei1),
    };

    [Fact]
    public void Read_AsksForTheTotalsCellsAndTheEightColumnsInOneCall()
    {
        var reader = Reader(Cells());

        GclReader.Read(reader, "wb.xlsx", V02.Structure(), scanBelowTable: false);

        reader.Received(1).ReadCells("wb.xlsx", Sheet, Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[]
        {
            "B3", "B4", "B5", "B6", "C3", "C4", "C5", "D7", "E7", "F7",
            "B10:B13", "C10:C13", "D10:D13", "E10:E13", "F10:F13", "G10:G13", "H10:H13", "I10:I13",
        })));
    }

    [Fact]
    public void Read_TotalsComeFromTheirCells_AmountsFromTheAmountColumns()
    {
        var rows = GclReader.Read(Reader(Cells()), "wb.xlsx", V02.Structure(), scanBelowTable: false).Rows;

        var totals = rows.Single(r => r.Kind == GclRowKind.Totals);
        totals.Cells.Keys.Should().BeEquivalentTo("E", "F");
        (totals.Cell("E")!.Address, totals.Cell("E")!.NativeValue).Should().Be(("E7", 12.0));
        (totals.Cell("F")!.Address, totals.Cell("F")!.NativeValue).Should().Be(("F7", 3.0));
        rows.Single(r => r.Key == "row-10").Cell("G")!.NativeValue.Should().Be(3.0);
    }

    [Fact]
    public void Read_ARowIsUsed_WhenAnyOfTheNewColumnsHoldsContent()
    {
        var rows = GclReader.Read(Reader(Cells()), "wb.xlsx", V02.Structure(), scanBelowTable: false).Rows;

        rows.Where(r => r.Kind == GclRowKind.Incident).Select(r => r.IsUsed).Should().Equal(true, true, true, true);
        rows.Single(r => r.Key == "row-13").Cells.Keys.Should().BeEquivalentTo("B", "C", "D", "E", "F", "G", "H", "I");
    }

    [Fact]
    public void Read_TotalsConfiguredOnAnotherRow_AreReadThere()
    {
        var structure = GclStructureLoader.Load(V02.StructureJson(
            totals: """{"row":7,"labelColumn":"D","label":"Total","grossCostsCell":"F8","recoveriesCell":"G8"}"""), "v02");
        var cells = Cells();
        cells["F8"] = Number(5);
        var reader = Reader(cells);

        var totals = GclReader.Read(reader, "wb.xlsx", structure, scanBelowTable: false).Rows
            .Single(r => r.Kind == GclRowKind.Totals);

        reader.Received(1).ReadCells("wb.xlsx", Sheet, Arg.Is<IReadOnlyList<string>>(a => a.Contains("F8") && a.Contains("G8")));
        (totals.RowNumber, totals.Cell("F")!.Address, totals.Cell("F")!.NativeValue).Should().Be((7, "F8", 5.0));
        totals.Cell("G")!.Text.Should().BeNull();
    }
}
