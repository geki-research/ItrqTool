using FluentAssertions;
using NSubstitute;
using ItrqTool.Domain;
using ItrqTool.Tasks.InformationSharingAgreementsValidation;
using Xunit;
using static ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation.IsaTestData;

namespace ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation;

public sealed class IsaReaderTests
{
    private static IExcelStructureReader Reader(
        Dictionary<string, ExcelCellStructure> cells, IReadOnlyList<ExcelRowStructure>? rows = null)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadCells("wb.xlsx", Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(cells);
        reader.ReadRows("wb.xlsx", Sheet).Returns(rows ?? []);
        return reader;
    }

    private static Dictionary<string, ExcelCellStructure> Cells() => new()
    {
        ["B4"] = Text("FS-ISAC"), ["C4"] = DateDv(new DateTime(2023, 1, 4)), ["D4"] = DateDv(), ["E4"] = Text("Threat intel"),
        ["C5"] = DateDv(), ["D5"] = DateDv(),
        ["C6"] = DateDv(), ["D6"] = DateDv(), ["E6"] = Text("<tbd>"),
        ["C7"] = DateDv(), ["D7"] = DateDv(),
    };

    [Fact]
    public void Read_AsksForTheFourTableColumnsInOneCall()
    {
        var reader = Reader(Cells());

        IsaReader.Read(reader, "wb.xlsx", Structure(), scanBelowTable: false);

        reader.Received(1).ReadCells("wb.xlsx", Sheet, Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[]
        {
            "B4:B7", "C4:C7", "D4:D7", "E4:E7",
        })));
        reader.DidNotReceive().ReadRows(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public void Read_BuildsEveryTableRow_WithUsedFlagsAndDv()
    {
        var result = IsaReader.Read(Reader(Cells()), "wb.xlsx", Structure(), scanBelowTable: false);

        result.RowsOutsideTable.Should().BeEmpty();
        result.Rows.Select(r => (r.Key, r.RowNumber, r.IsUsed)).Should().Equal(
            ("row-4", 4, true), ("row-5", 5, false), ("row-6", 6, true), ("row-7", 7, false));

        var first = result.Rows[0];
        (first.QuestionText, first.QuestionNumber).Should().Be(("name header", (string?)null));
        first.Cell("B")!.Value.Should().Be("FS-ISAC");
        first.Cell("C")!.NativeValue.Should().Be(new DateTime(2023, 1, 4));
        (first.Cell("D")!.DvType, first.Cell("D")!.DvOperator, first.Cell("D")!.DvFormula, first.Cell("D")!.Text)
            .Should().Be(("Date", "GreaterThan", "1", (string?)null));
        result.Rows[1].Cell("B")!.Text.Should().BeNull("a cell the reader does not return is blank");
    }

    [Fact]
    public void Read_APlaceholder_HasNoValue_ButMarksTheRowAsUsed()
    {
        var row6 = IsaReader.Read(Reader(Cells()), "wb.xlsx", Structure(), scanBelowTable: false).Rows[2];

        row6.IsUsed.Should().BeTrue();
        (row6.Cell("E")!.IsPlaceholder, row6.Cell("E")!.Value).Should().Be((true, (string?)null));
    }

    [Theory]
    [InlineData("<tbd", true)]
    [InlineData("n/a>", true)]
    [InlineData("  < x >  ", true)]
    [InlineData("a < b", false)]
    [InlineData("FS-ISAC", false)]
    public void IsPlaceholderText_StartsWithLessThanOrEndsWithGreaterThan(string text, bool expected) =>
        IsaCell.IsPlaceholderText(text).Should().Be(expected);

    [Fact]
    public void Read_ScanBelowTable_ListsPopulatedRowsBelowTheLastRow()
    {
        var rows = new[]
        {
            new ExcelRowStructure(5, new Dictionary<string, ExcelCellStructure> { ["B"] = Text("inside") }),
            new ExcelRowStructure(9, new Dictionary<string, ExcelCellStructure>
            {
                ["E"] = Text("scope"), ["C"] = Text(" "), ["AA"] = Text("x"), ["B"] = Text("ENISA"),
            }),
            new ExcelRowStructure(10, new Dictionary<string, ExcelCellStructure> { ["D"] = Text("") }),
        };

        var result = IsaReader.Read(Reader(Cells(), rows), "wb.xlsx", Structure(), scanBelowTable: true);

        result.RowsOutsideTable.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new IsaRowOutsideTable(9, ["B9", "E9", "AA9"]));
    }

    [Fact]
    public void Read_RangeRefListOfADateColumn_IsResolvedFromItsCells()
    {
        var cells = Cells();
        cells["C5"] = ListCell("Threat intel", "Lists!$A$1:$A$2");
        cells["E5"] = ListCell("Threat intel", "Lists!$A$1:$A$2");
        var reader = Reader(cells);
        reader.ReadCells("wb.xlsx", "Lists", Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "A1:A2" })))
            .Returns(new Dictionary<string, ExcelCellStructure> { ["A1"] = Text("Threat intel"), ["A2"] = Text("Other") });

        var row = IsaReader.Read(reader, "wb.xlsx", Structure(), scanBelowTable: false).Rows[1];

        row.Cell("C")!.DvListValues.Should().Equal("Threat intel", "Other");
        row.Cell("E")!.DvListValues.Should().BeNull("no check uses the list of the scope column");
    }

    [Fact]
    public void Read_WithoutResolvingLists_ReadsNoListSource()
    {
        var cells = Cells();
        cells["C5"] = ListCell("Threat intel", "Lists!$A$1:$A$2");
        var reader = Reader(cells);

        IsaReader.Read(reader, "wb.xlsx", Structure(), scanBelowTable: false, resolveLists: false)
            .Rows[1].Cell("C")!.DvListValues.Should().BeNull();

        reader.DidNotReceive().ReadCells("wb.xlsx", "Lists", Arg.Any<IReadOnlyList<string>>());
    }
}
