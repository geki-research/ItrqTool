using FluentAssertions;
using Xunit;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.Tests.Shared;

public sealed class HeaderRenamesTests
{
    private static IReadOnlyList<HeaderRename> Find((string, string)[] matched, string[]? extraOld = null, string[]? extraNew = null)
        => HeaderRenames.Find(matched,
            matched.Select(m => m.Item1).Concat(extraOld ?? []), matched.Select(m => m.Item2).Concat(extraNew ?? []));

    [Fact]
    public void AllQuestionsWentToANewName_IsARename()
    {
        var renames = Find([("A", "B"), ("A", "B"), ("C", "C")]);

        renames.Should().Equal(new HeaderRename("A", "B", 2));
        HeaderRenames.IsMove("A", "B", renames).Should().BeFalse();
        HeaderRenames.IsMove("C", "C", renames).Should().BeFalse();
    }

    [Fact]
    public void OldNameStillThere_IsAMove()
    {
        var renames = Find([("A", "B"), ("A", "A")]);

        renames.Should().BeEmpty();
        HeaderRenames.IsMove("A", "B", renames).Should().BeTrue();
    }

    [Fact]
    public void OldNameOnlyLeftInAnUnmatchedQuestion_IsAMove()
        => Find([("A", "B")], extraNew: ["A"]).Should().BeEmpty();

    [Fact]
    public void NewNameExistedBefore_IsAMove()
        => Find([("A", "B")], extraOld: ["B"]).Should().BeEmpty();

    [Fact]
    public void SectionSplitOrMerged_IsNotARename()
    {
        Find([("A", "B"), ("A", "C")]).Should().BeEmpty();
        Find([("A", "C"), ("B", "C")]).Should().BeEmpty();
    }

    [Fact]
    public void OnlyTheLineBreakStyleDiffers_IsNeither()
    {
        Find([("A\r\nx", "A\nx")]).Should().BeEmpty();
        HeaderRenames.IsMove("A\r\nx", "A\nx", []).Should().BeFalse();
    }

    [Fact]
    public void NameThatOnlyOneYearHas_IsNoMove_AndNamedOncePerName()
    {
        var renames = Find([("", "A"), ("", "A"), ("", "B"), ("C", "C")]);

        renames.Should().Equal(new HeaderRename("", "A", 2), new HeaderRename("", "B", 1));
        HeaderRenames.IsMove("", "A", renames).Should().BeFalse();
        HeaderRenames.IsMove("A", "", []).Should().BeFalse();
    }
}
