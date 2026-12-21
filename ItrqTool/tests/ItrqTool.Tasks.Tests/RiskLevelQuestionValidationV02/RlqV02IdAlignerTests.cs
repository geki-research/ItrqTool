using FluentAssertions;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.RiskLevelQuestionValidationV02;
using Xunit;

namespace ItrqTool.Tasks.Tests.RiskLevelQuestionValidationV02;

// RlqV02IdAligner matches across years by XrefId only; everything else is AlignmentEngine's result. Where the
// two differ, the test states the engine's outcome too, so it cannot pass vacuously.
public sealed class RlqV02IdAlignerTests
{
    private const string Outages = "How many outages did the critical systems have?";
    private const string Backups = "Describe the backup concept of the unit in detail.";

    private static RlqV02Question Q(int row, string? xref, string text) => new(
        RowNumber: row, XrefId: xref, OriginalText: text, QuestionText: text, SectionName: "Section",
        QuestionNumber: null, Guidance: null, RequestedType: null, PreviousAnswer: null, Answer: null,
        AnswerDvType: null, AnswerDvFormula: null, AnswerDvOperator: null, AnswerDvFormula2: null,
        MaterialChange: null, MaterialChangeDvType: null, MaterialChangeDvFormula: null,
        MaterialChangeDvOperator: null, MaterialChangeDvFormula2: null,
        ProvidedBy: null, ExplanationRows: [], HowExplanation: null);

    [Fact]
    public void WordingMatchesAnotherQuestion_StillMatchedByXrefId()
    {
        // x1 and x2 swapped their wording since last year.
        RlqV02Question[] current  = [Q(6, "x1", Outages), Q(7, "x2", Backups)];
        RlqV02Question[] previous = [Q(6, "x1", Backups), Q(7, "x2", Outages)];
        AlignmentEngine.Align(current, current, previous).Aligned
            .Should().OnlyContain(a => a.CrossYear == CrossYearOutcome.XrefIdConflict && a.PreviousMatch == null);

        var aligned = RlqV02IdAligner.Align(current, current, previous).Aligned;

        aligned.Should().OnlyContain(a => a.CrossYear == CrossYearOutcome.Agree);
        aligned[0].PreviousMatch.Should().BeSameAs(previous[0]);
        aligned[1].PreviousMatch.Should().BeSameAs(previous[1]);
        aligned.Should().OnlyContain(a => a.MatcherCandidate == null && a.MatcherBaseScore == null);
    }

    [Fact]
    public void WordingChangedCompletely_AlsoAgainstTheTemplate_StillMatchedByXrefId()
    {
        RlqV02Question[] current  = [Q(6, "x1", Outages)];
        RlqV02Question[] template = [Q(6, "x1", "zzz")];
        RlqV02Question[] previous = [Q(6, "x1", "qqq")];
        AlignmentEngine.Align(current, template, previous).Aligned.Single()
            .CrossYear.Should().Be(CrossYearOutcome.SameXrefIdTextDiverged);

        var a = RlqV02IdAligner.Align(current, template, previous).Aligned.Single();

        a.CrossYear.Should().Be(CrossYearOutcome.Agree);
        a.PreviousMatch.Should().BeSameAs(previous[0]);
        a.TextMismatched.Should().BeTrue("the within-year comparison is untouched");
    }

    [Fact]
    public void NewXrefIdWithKnownWording_IsNotMatched()
    {
        RlqV02Question[] current  = [Q(6, "x9", Outages)];
        RlqV02Question[] previous = [Q(6, "x1", Outages)];
        AlignmentEngine.Align(current, current, previous).Aligned.Single()
            .CrossYear.Should().Be(CrossYearOutcome.NewXrefIdWithLookalike);

        var a = RlqV02IdAligner.Align(current, current, previous).Aligned.Single();

        a.CrossYear.Should().Be(CrossYearOutcome.Neither);
        a.PreviousMatch.Should().BeNull();
        a.MatcherCandidate.Should().BeNull();
    }

    [Fact]
    public void NoPreviousQuestions_NothingIsMatched() =>
        RlqV02IdAligner.Align([Q(6, "x1", Outages)], [], []).Aligned.Single()
            .CrossYear.Should().Be(CrossYearOutcome.Neither);

    [Fact]
    public void WithinYearRemovedAndMalformedKeys_AreTheEngines()
    {
        // Blank and duplicated keys, an added, a removed and a row-shifted question.
        RlqV02Question[] current  = [Q(6, "x1", "a"), Q(7, null, "b"), Q(8, "x3", "c"), Q(9, "dup", "d"), Q(10, "dup", "e")];
        RlqV02Question[] template = [Q(5, "x1", "a"), Q(7, "x2", "b"), Q(11, " ", "f")];
        RlqV02Question[] previous = [Q(6, "x1", "a"), Q(7, "x3", "c"), Q(8, "x3", "c"), Q(9, "dup", "d")];
        var engine = AlignmentEngine.Align(current, template, previous);

        var result = RlqV02IdAligner.Align(current, template, previous);

        result.MalformedKeys.Should().Equal(engine.MalformedKeys).And.HaveCount(6);
        result.WithinYearRemoved.Should().Equal(engine.WithinYearRemoved).And.ContainSingle();
        result.Aligned.Select(a => (a.Current, a.WithinYear, a.TemplateMatch, a.RowShifted, a.TextMismatched))
            .Should().Equal(engine.Aligned.Select(a => (a.Current, a.WithinYear, a.TemplateMatch, a.RowShifted, a.TextMismatched)));
        result.Aligned.Select(a => a.CrossYear).Should().Equal(
            CrossYearOutcome.Agree,
            CrossYearOutcome.NotEvaluatedMalformedKey,   // blank own key
            CrossYearOutcome.Neither,                    // x3 is duplicated in the previous year
            CrossYearOutcome.NotEvaluatedMalformedKey,
            CrossYearOutcome.NotEvaluatedMalformedKey);  // duplicated own key, although "dup" exists last year
    }
}
