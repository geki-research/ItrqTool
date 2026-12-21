using FluentAssertions;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.Tests.QuestionnaireValidation.Clq;
using Xunit;
using static ItrqTool.Tasks.Tests.QuestionnaireValidation.Clq.ClqBaselineTestHarness;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Alignment;

// The generic XrefId-only aligner on a non-RLQ record; RlqV02IdAlignerTests cover it in depth for RLQ. Each test
// states the engine's outcome too, so it cannot pass vacuously.
public sealed class XrefIdOnlyAlignerTests
{
    private const string Outages = "How many outages did the critical systems have?";
    private const string Backups = "Describe the backup concept of the unit in detail.";

    [Fact]
    public void WordingSwappedBetweenTwoIds_MatchedByXrefId()
    {
        TestBaselineQuestion[] current  = [Q(6, "x1", questionText: Outages), Q(7, "x2", questionText: Backups)];
        TestBaselineQuestion[] previous = [Q(6, "x1", questionText: Backups), Q(7, "x2", questionText: Outages)];
        AlignmentEngine.Align(current, current, previous).Aligned
            .Should().OnlyContain(a => a.CrossYear == CrossYearOutcome.XrefIdConflict);

        var aligned = XrefIdOnlyAligner.Align(current, current, previous).Aligned;

        aligned.Should().OnlyContain(a => a.CrossYear == CrossYearOutcome.Agree);
        aligned[0].PreviousMatch.Should().BeSameAs(previous[0]);
        aligned[1].PreviousMatch.Should().BeSameAs(previous[1]);
    }

    [Fact]
    public void NewXrefIdWithKnownWording_IsNotMatched()
    {
        TestBaselineQuestion[] current  = [Q(6, "x9", questionText: Outages)];
        TestBaselineQuestion[] previous = [Q(6, "x1", questionText: Outages)];
        AlignmentEngine.Align(current, current, previous).Aligned.Single()
            .CrossYear.Should().Be(CrossYearOutcome.NewXrefIdWithLookalike);

        var a = XrefIdOnlyAligner.Align(current, current, previous).Aligned.Single();

        a.CrossYear.Should().Be(CrossYearOutcome.Neither);
        a.PreviousMatch.Should().BeNull();
    }

    // The aligner does not run the engine's matcher, so what it takes over is compared with a full engine run:
    // blank and duplicated keys in all three workbooks, added, removed, row-shifted and reworded questions.
    [Fact]
    public void EverythingButTheCrossYearOutcome_EqualsTheEngine()
    {
        TestBaselineQuestion[] current  = [Q(6, "x1", questionText: "a"), Q(7, null), Q(8, "x3"), Q(9, "dup"), Q(10, "dup"), Q(11, "new")];
        TestBaselineQuestion[] template = [Q(5, "x1", questionText: "b"), Q(7, "x2"), Q(8, "x3"), Q(12, " ")];
        TestBaselineQuestion[] previous = [Q(6, "x1"), Q(7, "x3"), Q(8, "x3"), Q(9, "dup"), Q(10, "")];
        var engine = AlignmentEngine.Align(current, template, previous);

        var result = XrefIdOnlyAligner.Align(current, template, previous);

        result.MalformedKeys.Should().Equal(engine.MalformedKeys).And.HaveCount(7);
        result.WithinYearRemoved.Should().Equal(engine.WithinYearRemoved).And.ContainSingle();
        result.Aligned.Select(a => (a.Current, a.WithinYear, a.TemplateMatch, a.RowShifted, a.TextMismatched, a.XrefIdCounterpart))
            .Should().Equal(engine.Aligned.Select(a => (a.Current, a.WithinYear, a.TemplateMatch, a.RowShifted, a.TextMismatched, a.XrefIdCounterpart)));
    }
}
