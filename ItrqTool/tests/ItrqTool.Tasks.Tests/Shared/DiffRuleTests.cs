using FluentAssertions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.Tests.Shared;

/// <summary>The invisible part of a cell: several conditional formats, items behind a reference, covered cells.</summary>
public sealed class DiffRuleTests
{
    private static readonly ExcelConditionalFormat Contains = new("ContainsText", "Equal", "<", null);
    private static readonly ExcelConditionalFormat Blank = new("IsBlank", "Equal", null, null);

    private static CellRules List(string source, params string[]? items) => new("List", null, source, null, [], items);

    [Fact]
    public void Formats_AllOfThemCount()
    {
        CfComparer.IsCfChanged([Contains], [Contains, Blank]).Should().BeTrue();
        CfComparer.IsCfChanged([Contains, Blank], [Blank, Contains]).Should().BeTrue("the first one that applies wins");
        CfComparer.IsCfChanged([Contains, Blank], [Contains, Blank]).Should().BeFalse();
        CfComparer.IsCfChanged([], []).Should().BeFalse();
    }

    [Fact]
    public void Formats_AreShownInWords()
    {
        CfDisplayFormatter.FormatAll([Contains, Blank]).Should().Be("text contains \"<\"; blank");
        CfDisplayFormatter.FormatAll([]).Should().Be("—");
        CfDisplayFormatter.Format("Top10", "Equal", "10", null).Should().Be("Top10 (10)");
    }

    [Fact]
    public void ItemsBehindAReference_ArePartOfTheRule()
    {
        CellRules.DvDiffers(List("Lists!A1:A2", "a", "b"), List("Lists!A1:A2", "a", "c")).Should().BeTrue();
        CellRules.DvDiffers(List("Lists!A1:A2", "a", "b"), List("Lists!A1:A2", "a", "b")).Should().BeFalse();
        CellRules.DvDiffers(List("Lists!A1:A2", "a", "b"), List("Lists!A1:A2", null)).Should().BeFalse("unread items are not compared");
        List("Lists!A1:A2", "a", "b").DvDisplay.Should().Be("List: Lists!A1:A2 (a | b)");
    }

    [Fact]
    public void RuleWithoutACondition_IsShownInTheDiffs()
        => new CellRules("AnyValue", null, null, null, []).DvDisplay.Should().Be("Any value");

    [Fact]
    public void CoveredCell_HasNoRules()
    {
        var cell = new ExcelCellStructure(null, "List", "\"1,2\"", null, IsCoveredByMerge: true);

        CellRules.Of(cell).HasAny.Should().BeFalse();
        DiffCells.From("x", 0, "G", new ExcelRowStructure(5, new Dictionary<string, ExcelCellStructure> { ["G"] = cell }))
            .Should().BeNull();
    }

    [Theory]
    [InlineData("a\r\nb", "a\nb", true)]
    [InlineData("a\rb", "a\nb", true)]
    [InlineData(null, "", true)]
    [InlineData("a b", "a  b", false)]
    [InlineData("a", "a ", false)]
    [InlineData("IT", "It", false)]
    public void Texts_OnlyTheLineBreakStyleIsIgnored(string? a, string? b, bool same)
        => DiffText.Same(a, b).Should().Be(same);

    [Fact]
    public void Cells_ArePairedByRole_NotByColumn()
    {
        static DiffCell Cell(string column, string text) => new("strengths", 0, column, 4, text, CellRules.None);

        DiffCells.Compare([Cell("E", "x")], [Cell("G", "x")]).Should().BeEmpty();
        var change = DiffCells.Compare([Cell("E", "x")], [Cell("G", "y")]).Should().ContainSingle().Subject;
        change.TextChanged.Should().BeTrue();
        change.Old!.Address.Should().Be("E4");
        change.New!.Address.Should().Be("G4");
        DiffCells.Compare([Cell("E", "x")], []).Should().ContainSingle().Which.New.Should().BeNull();
    }
}
