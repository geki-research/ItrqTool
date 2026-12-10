using FluentAssertions;
using NSubstitute;
using ItrqTool.Domain;
using ItrqTool.Tasks.RiskLevelExposureValidation;
using Xunit;
using static ItrqTool.Tasks.Tests.RiskLevelExposureValidation.RleTestData;

namespace ItrqTool.Tasks.Tests.RiskLevelExposureValidation;

public sealed class RleReaderTests
{
    private const string Sheet = "IT Risk Level Assessment";

    private static IExcelStructureReader Reader(Dictionary<string, ExcelCellStructure> cells)
    {
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadCells("wb.xlsx", Sheet, Arg.Any<IReadOnlyList<string>>()).Returns(cells);
        return reader;
    }

    private static Dictionary<string, ExcelCellStructure> CleanCells() => new()
    {
        ["D3"] = Text("IT security risk"),
        ["E4"] = Text("1"), ["F4"] = Text("old"), ["G4"] = ListCell("2", native: 2.0),
        ["H4"] = Text("why"), ["K4"] = Text("Unit-A"),
        ["D5"] = Text("IT change risk"),
        ["G6"] = ListCell("3"),
    };

    [Fact]
    public void Read_AsksForTheNameAndAnswerCellsOfEveryDomain()
    {
        var reader = Reader(CleanCells());

        RleReader.Read(reader, "wb.xlsx", Structure());

        reader.Received(1).ReadCells("wb.xlsx", Sheet, Arg.Is<IReadOnlyList<string>>(a =>
            a.SequenceEqual(new[] { "D3", "E4", "F4", "G4", "H4", "K4", "D5", "E6", "F6", "G6", "H6", "K6" })));
    }

    [Fact]
    public void Read_MapsTheAnswerRowCells_AndBlanksToNull()
    {
        var result = RleReader.Read(Reader(CleanCells()), "wb.xlsx", Structure());

        result.HeaderMismatches.Should().BeEmpty();
        var q = result.Questions[0];
        q.RowNumber.Should().Be(4);
        q.Domain.Should().Be("IT security risk");
        q.XrefId.Should().Be("IT security risk");
        q.PreviousAnswer.Should().Be("1");
        q.PreviousExplanation.Should().Be("old");
        q.Answer.Should().Be("2");
        q.AnswerNativeValue.Should().Be(2.0);
        q.Explanation.Should().Be("why");
        q.ProvidedBy.Should().Be("Unit-A");
        q.AnswerDvType.Should().Be("List");
        q.AnswerDvListValues.Should().Equal("1", "2", "3", "4");

        var blank = result.Questions[1];
        blank.RowNumber.Should().Be(6);
        blank.Explanation.Should().BeNull();
        blank.ProvidedBy.Should().BeNull();
    }

    [Fact]
    public void Read_WrongOrEmptyDomainName_IsAMismatch()
    {
        var cells = CleanCells();
        cells["D3"] = Text("IT security risks");
        cells.Remove("D5");

        var result = RleReader.Read(Reader(cells), "wb.xlsx", Structure());

        result.HeaderMismatches.Should().Equal(
            new RleDomainHeaderMismatch(3, "D", "IT security risk", "IT security risks"),
            new RleDomainHeaderMismatch(5, "D", "IT change risk", null));
    }

    [Fact]
    public void Read_DomainNameWithSurroundingSpaces_Matches()
    {
        var cells = CleanCells();
        cells["D3"] = Text("  IT security risk ");

        RleReader.Read(Reader(cells), "wb.xlsx", Structure()).HeaderMismatches.Should().BeEmpty();
    }

    [Fact]
    public void Read_RangeRefList_IsResolvedFromItsCells()
    {
        var cells = CleanCells();
        cells["G4"] = ListCell("2", formula: "Lists!$A$1:$A$2");
        var reader = Reader(cells);
        reader.ReadCells("wb.xlsx", "Lists", Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "A1:A2" })))
            .Returns(new Dictionary<string, ExcelCellStructure> { ["A1"] = Text("low"), ["A2"] = Text("high") });

        var q = RleReader.Read(reader, "wb.xlsx", Structure()).Questions[0];

        q.AnswerDvListValues.Should().Equal("low", "high");
    }
}
