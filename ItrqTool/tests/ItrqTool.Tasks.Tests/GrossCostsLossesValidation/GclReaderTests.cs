using FluentAssertions;
using NSubstitute;
using ItrqTool.Domain;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using Xunit;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

public sealed class GclReaderTests
{
    private static IExcelStructureReader Reader(
        Dictionary<string, ExcelCellStructure> cells, IReadOnlyList<ExcelRowStructure>? rows = null)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadCells("wb.xlsx", Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(cells);
        reader.ReadRows("wb.xlsx", Sheet).Returns(rows ?? []);
        return reader;
    }

    private static Dictionary<string, ExcelCellStructure> CleanCells() => new()
    {
        ["B3"] = Text("Reference year"), ["C3"] = Number(2025),
        ["B4"] = Text("Year type"), ["C4"] = ListCell("Calendar year", YearTypeList),
        ["B5"] = Text("Reference period"), ["C5"] = ListCell("< Reference period >", PeriodList),
        ["B6"] = Text("Comments"),
        ["D7"] = Text("Total"), ["E7"] = Number(3), ["F7"] = Text("< Total recoveries > "),
        ["B10"] = Number(1), ["C10"] = Text("2025-03-01", new DateTime(2025, 3, 1)), ["D10"] = Text("INC-1"),
        ["E10"] = Number(3), ["F10"] = Number(0),
        ["B11"] = Number(2),
        ["B12"] = Number(3), ["E12"] = Text("<tbd>"),
        ["B13"] = Number(4),
    };

    [Fact]
    public void Read_AsksForLabelsValuesTotalsAndTheTableColumnsInOneCall()
    {
        var reader = Reader(CleanCells());

        GclReader.Read(reader, "wb.xlsx", Structure(), scanBelowTable: false);

        reader.Received(1).ReadCells("wb.xlsx", Sheet, Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[]
        {
            "B3", "B4", "B5", "B6", "C3", "C4", "C5", "D7", "E7", "F7",
            "B10:B13", "C10:C13", "D10:D13", "E10:E13", "F10:F13",
        })));
        reader.DidNotReceive().ReadRows(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public void Read_BuildsFieldTotalsAndEveryTableRow()
    {
        var result = GclReader.Read(Reader(CleanCells()), "wb.xlsx", Structure(), scanBelowTable: false);

        result.LabelMismatches.Should().BeEmpty();
        result.Rows.Select(r => (r.Kind, r.Key, r.RowNumber)).Should().Equal(
            (GclRowKind.Field, "C3", 3), (GclRowKind.Field, "C4", 4), (GclRowKind.Field, "C5", 5),
            (GclRowKind.Totals, "totals", 7),
            (GclRowKind.Incident, "row-10", 10), (GclRowKind.Incident, "row-11", 11),
            (GclRowKind.Incident, "row-12", 12), (GclRowKind.Incident, "row-13", 13));

        var year = result.Rows[0];
        (year.Role, year.QuestionText, year.QuestionNumber).Should().Be(("referenceYear", "Reference year", (string?)null));
        year.Cell("C")!.NativeValue.Should().Be(2025.0);
        result.Rows[1].Cell("C")!.DvListValues.Should().Equal("Calendar year", "Accounting year");

        var incident = result.Rows[4];
        (incident.IsUsed, incident.QuestionNumber, incident.QuestionText).Should().Be((true, "1", "number header"));
        incident.Cell("C")!.NativeValue.Should().Be(new DateTime(2025, 3, 1));
        result.Rows[5].IsUsed.Should().BeFalse("only the pre-filled number is present");
    }

    [Fact]
    public void Read_Placeholders_HaveNoValue_ButStillMarkTheRowAsUsed()
    {
        var result = GclReader.Read(Reader(CleanCells()), "wb.xlsx", Structure(), scanBelowTable: false);

        var period = result.Rows[2].Cell("C")!;
        (period.IsPlaceholder, period.Value).Should().Be((true, (string?)null));
        result.Rows[3].Cell("F")!.IsPlaceholder.Should().BeTrue("trailing spaces are trimmed first");
        var row12 = result.Rows[6];
        row12.IsUsed.Should().BeTrue();
        row12.Cell("E")!.Value.Should().BeNull();
    }

    [Theory]
    [InlineData("<tbd", true)]
    [InlineData("n/a>", true)]
    [InlineData("  < x >  ", true)]
    [InlineData("a < b", false)]
    [InlineData("0", false)]
    public void IsPlaceholderText_StartsWithLessThanOrEndsWithGreaterThan(string text, bool expected) =>
        GclCell.IsPlaceholderText(text).Should().Be(expected);

    [Fact]
    public void Read_WrongOrEmptyLabels_AreMismatches()
    {
        var cells = CleanCells();
        cells["B4"] = Text("Year  type");
        cells.Remove("D7");

        var result = GclReader.Read(Reader(cells), "wb.xlsx", Structure(), scanBelowTable: false);

        result.LabelMismatches.Should().Equal(
            new GclLabelMismatch("B4", "Year type", "Year  type"),
            new GclLabelMismatch("D7", "Total", null));
    }

    [Fact]
    public void Read_LabelWithSurroundingSpaces_Matches()
    {
        var cells = CleanCells();
        cells["B6"] = Text("  Comments ");

        GclReader.Read(Reader(cells), "wb.xlsx", Structure(), scanBelowTable: false).LabelMismatches.Should().BeEmpty();
    }

    [Fact]
    public void Read_ScanBelowTable_ListsPopulatedRowsBelowTheLastRow()
    {
        var rows = new[]
        {
            new ExcelRowStructure(12, new Dictionary<string, ExcelCellStructure> { ["B"] = Number(3) }),
            new ExcelRowStructure(15, new Dictionary<string, ExcelCellStructure>
            {
                ["D"] = Text("INC-9"), ["B"] = Text(" "), ["AA"] = Text("x"), ["E"] = Number(4),
            }),
        };

        var result = GclReader.Read(Reader(CleanCells(), rows), "wb.xlsx", Structure(), scanBelowTable: true);

        result.RowsOutsideTable.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new GclRowOutsideTable(15, ["D15", "E15", "AA15"]));
    }

    [Fact]
    public void Read_RangeRefList_IsResolvedFromItsCells()
    {
        var cells = CleanCells();
        cells["C4"] = ListCell("Calendar year", "Lists!$A$1:$A$2");
        var reader = Reader(cells);
        reader.ReadCells("wb.xlsx", "Lists", Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "A1:A2" })))
            .Returns(new Dictionary<string, ExcelCellStructure> { ["A1"] = Text("Calendar year"), ["A2"] = Text("Fiscal") });

        var row = GclReader.Read(reader, "wb.xlsx", Structure(), scanBelowTable: false).Rows[1];

        row.Cell("C")!.DvListValues.Should().Equal("Calendar year", "Fiscal");
    }
}
