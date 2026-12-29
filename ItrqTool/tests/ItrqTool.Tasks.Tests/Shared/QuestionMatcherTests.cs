using FluentAssertions;
using Xunit;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.Tests.Shared;

public sealed class QuestionMatcherTests
{
    private static MatchKey K(string text, string section = "S", string? number = null) => new(text, section, number);

    private static int[] Pairs(MatchKey[] previous, MatchKey[] current)
        => QuestionMatcher.Match(previous, current).Select(m => m.PreviousIndex).ToArray();

    [Fact]
    public void IdenticalText_WinsOverSimilarTextWithSameSectionAndNumber()
    {
        MatchKey[] previous =
        [
            K("Number of employees with a permanent contract", number: "7a"),
            K("Number of employees with a fixed-term contract", number: "7b"),
        ];

        Pairs(previous, [K("Number of employees with a fixed-term contract", number: "7a")]).Should().Equal(1);
    }

    [Fact]
    public void OneIdenticalText_WinsOverSeveralSimilarPairs()
    {
        // Pairing everything one row down gives three near-identical pairs with bonuses; keeping the identical
        // pair leaves the others with poorer partners. The identical one must still win.
        MatchKey[] previous =
            [K("Reason number 1 for failure", number: "b"), K("Reason number 2 for failure", number: "c"), K("Reason number 3 for failure", number: "d")];
        MatchKey[] current =
            [K("Reason number 2 for failure", number: "b"), K("Reason number 5 for failure", number: "c"), K("Reason number 6 for failure", number: "d")];

        Pairs(previous, current)[0].Should().Be(1);
    }

    [Fact]
    public void ExactText_WinsOverTheSameTextInOtherCase()
        => Pairs([K("is IT risk assessed?", number: "1"), K("Is IT risk assessed?", "Other", "9")],
                 [K("Is IT risk assessed?", number: "1")]).Should().Equal(1);

    [Fact]
    public void SameTextTwice_SectionAndNumberDecide()
        => Pairs([K("How many findings?", "Security", "9"), K("How many findings?", "Change", "24")],
                 [K("How many findings?", "Change", "24")]).Should().Equal(1);

    [Fact]
    public void Similarity_NeverContainsABonus()
    {
        var match = QuestionMatcher.Match([K("abcd", number: "1"), K("wxyz", number: "1")], [K("abcx", number: "1")]).Single();

        match.PreviousIndex.Should().Be(0);
        match.Similarity.Should().BeApproximately(0.75, 1e-9);
        match.SecondBest.Should().BeApproximately(0.0, 1e-9);
    }

    [Fact]
    public void NothingSimilar_NoMatch()
        => Pairs([K("abcd")], [K("wxyz")]).Should().Equal(-1);

    [Fact]
    public void EmptySides()
    {
        QuestionMatcher.Match([K("a")], []).Should().BeEmpty();
        Pairs([], [K("a")]).Should().Equal(-1);
    }

    [Fact]
    public void Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => QuestionMatcher.Match([K("a")], [K("a")], cts.Token);

        act.Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public void SameTextSeveralTimes_NumberThenCellsThenOrderDecide()
    {
        static MatchKey Twin(string? number, string cells) => new("Please describe the measures", "S", number, cells);

        Pairs([Twin(null, "a"), Twin(null, "b"), Twin(null, "c")], [Twin(null, "x"), Twin(null, "y"), Twin(null, "z")])
            .Should().Equal([0, 1, 2], "nothing but the order tells them apart");
        Pairs([Twin(null, "a"), Twin(null, "b")], [Twin(null, "b"), Twin(null, "a")]).Should().Equal(1, 0);
        Pairs([Twin("1", "a"), Twin("2", "b")], [Twin("2", "a"), Twin("1", "b")]).Should().Equal(1, 0);
        Pairs([Twin(null, "a"), Twin(null, "b")], [Twin(null, "new"), Twin(null, "a"), Twin(null, "b")]).Should().Equal(-1, 0, 1);
    }
}
