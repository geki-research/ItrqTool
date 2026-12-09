using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV01;

// GdAnswerRequiredInputCell (v01) with an allowed-empty answer set: a listed answer may leave the
// checked cell blank; every other answer is checked as before.
public sealed class GdAnswerRequiredInputCellAllowedEmptyTests
{
    private static GdAnswer Answer(string? answerId, string? value, int anchorRow) =>
        new(AnswerId: answerId, AnchorRow: anchorRow, PreviousAnswer: null, Answer: value,
            MaterialChange: value, ProvidedBy: "Unit-A", Explanations: []);

    private static AlignmentResult<GdV01Question> Result(params GdAnswer[] answers) =>
        new([new AlignedQuestion<GdV01Question>(
                Current: new GdV01Question(10, "Q1", "orig", "What?", "G-ST", "1", answers),
                WithinYear: WithinYearJoin.JoinedByXrefId, TemplateMatch: null,
                RowShifted: false, TextMismatched: false, CrossYear: CrossYearOutcome.Neither,
                PreviousMatch: null, XrefIdCounterpart: null, MatcherCandidate: null, MatcherBaseScore: null)],
            [], []);

    private static IReadOnlyList<ValidationFinding> Run(string role, string column, IReadOnlySet<string>? allowed,
        AlignmentResult<GdV01Question> alignment)
    {
        var check = new GdAnswerRequiredInputCell(
            role == "answer" ? a => a.Answer : a => a.MaterialChange, a => a.ProvidedBy, role, column,
            GdPerAnswerEmit.AllSections, allowedEmptyAnswers: allowed);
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
    public void NoSet_IsTheShippedBehaviour()
    {
        Run("answer", "H", null, Result(Answer("A-01", null, 10)))
            .Should().ContainSingle().Which.CellAddresses.Should().Be("H10");
    }
}
