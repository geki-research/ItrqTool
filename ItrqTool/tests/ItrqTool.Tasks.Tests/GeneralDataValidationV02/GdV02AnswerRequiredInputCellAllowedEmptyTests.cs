using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV02;

// GdV02AnswerRequiredInputCell with an allowed-empty answer set: a listed answer may leave the
// checked cell blank; every other answer is checked as before.
public sealed class GdV02AnswerRequiredInputCellAllowedEmptyTests
{
    private static GdV02Answer Answer(string? answerId, string? value, int anchorRow) =>
        new(AnswerId: answerId, AnchorRow: anchorRow, PreviousAnswer: null, Answer: value,
            MaterialChange: value, HowExplanation: null, ProvidedBy: "Unit-A", Explanations: []);

    private static AlignmentResult<GdV02Question> Result(params GdV02Answer[] answers) =>
        new([new AlignedQuestion<GdV02Question>(
                Current: new GdV02Question(10, "Q1", "orig", "What?", "G-ST", "1", answers),
                WithinYear: WithinYearJoin.JoinedByXrefId, TemplateMatch: null,
                RowShifted: false, TextMismatched: false, CrossYear: CrossYearOutcome.Neither,
                PreviousMatch: null, XrefIdCounterpart: null, MatcherCandidate: null, MatcherBaseScore: null)],
            [], []);

    private static IReadOnlyList<ValidationFinding> Run(string role, string column, IReadOnlySet<string>? allowed,
        AlignmentResult<GdV02Question> alignment)
    {
        var check = new GdV02AnswerRequiredInputCell(
            role == "answer" ? a => a.Answer : a => a.MaterialChange, a => a.ProvidedBy, role, column,
            GdV02PerAnswerEmit.AllSections, allowedEmptyAnswers: allowed);
        return check.Run(alignment,
            new FindingEmitter(new Dictionary<string, FindingEvaluation>(), new FindingCatalogue(check.Descriptors)));
    }

    [Theory]
    [InlineData("answer", "H")]
    [InlineData("material-change", "L")]
    public void ListedBlankAnswer_IsNotReported_UnlistedBlankAnswerStillIs(string role, string column)
    {
        var findings = Run(role, column, new HashSet<string> { "Q1:A-01" },
            Result(Answer("A-01", null, 10), Answer("A-02", " ", 11)));

        findings.Should().ContainSingle().Which.CellAddresses.Should().Be($"{column}11");
    }

    [Fact]
    public void BareQidAnswer_IsMatchedByTheQuestionId()
    {
        Run("answer", "H", new HashSet<string> { "Q1" }, Result(Answer(null, null, 10)))
            .Should().BeEmpty();
    }

    [Fact]
    public void QuestionIdAlone_DoesNotCoverAnAnswerWithAnId()
    {
        Run("answer", "H", new HashSet<string> { "Q1" }, Result(Answer("A-01", null, 10)))
            .Should().ContainSingle().Which.CellAddresses.Should().Be("H10");
    }

    [Fact]
    public void EmptySet_BehavesLikeNoList()
    {
        Run("answer", "H", new HashSet<string>(), Result(Answer("A-01", null, 10)))
            .Should().ContainSingle().Which.CellAddresses.Should().Be("H10");
    }
}
