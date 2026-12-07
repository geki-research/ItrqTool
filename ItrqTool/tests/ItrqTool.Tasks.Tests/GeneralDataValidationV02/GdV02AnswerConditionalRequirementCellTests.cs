using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV02;

// Tests for GdV02AnswerConditionalRequirementCell: M (how-explanation) is required on an answer whose
// L (material-change) is a configured trigger. Per answer, at M{AnchorRow}.
public sealed class GdV02AnswerConditionalRequirementCellTests
{
    private static GdV02Answer Answer(string id, int row, string? l, string? m, string? providedBy = "Unit-A") =>
        new(AnswerId: id, AnchorRow: row, PreviousAnswer: null, Answer: "1", MaterialChange: l,
            HowExplanation: m, ProvidedBy: providedBy, Explanations: []);

    private static GdV02Question Question(params GdV02Answer[] answers) =>
        new(answers[0].AnchorRow, "G-ST-01", "Headcount?", "Headcount?", "Staff", "7", answers);

    private static AlignedQuestion<GdV02Question> Aq(GdV02Question q, WithinYearJoin join = WithinYearJoin.JoinedByXrefId) =>
        new(q, join, null, false, false, CrossYearOutcome.Neither, null, null, null, null);

    private static GdV02AnswerConditionalRequirementCell Check(params string[] triggers) =>
        new(a => a.HowExplanation, a => a.MaterialChange, a => a.ProvidedBy,
            role: "material-change-explanation", targetColumn: "M", triggerColumn: "L",
            triggerValues: triggers.Length == 0 ? ["Yes"] : triggers);

    private static IReadOnlyList<ValidationFinding> Run(
        GdV02AnswerConditionalRequirementCell check, params AlignedQuestion<GdV02Question>[] rows)
    {
        var emitter = new FindingEmitter(
            new Dictionary<string, FindingEvaluation>(), new FindingCatalogue(check.Descriptors));
        return check.Run(new AlignmentResult<GdV02Question>(rows, [], []), emitter);
    }

    [Fact]
    public void TriggerYes_MBlank_EmitsOneErrorAtM()
    {
        var finding = Run(Check(), Aq(Question(Answer("A-01", 11, "Yes", null)))).Should().ContainSingle().Subject;

        finding.Check.Should().Be(ValidationCheck.ConditionalRequirement);
        finding.Evaluation.Should().Be(FindingEvaluation.Error);
        finding.CellAddresses.Should().Be("M11");
        finding.ProvidedBy.Should().Be("Unit-A");
        finding.QuestionNumber.Should().Be("7");
        finding.CheckResult.Should().Be("M11 is required because L11 is 'Yes', but it is blank.");
    }

    [Fact]
    public void TriggerYes_MWhitespace_CountsAsBlank()
    {
        Run(Check(), Aq(Question(Answer("A-01", 11, "Yes", "   ")))).Should().ContainSingle();
    }

    [Fact]
    public void TriggerYes_MFilled_NoFinding()
    {
        Run(Check(), Aq(Question(Answer("A-01", 11, "Yes", "Definition changed")))).Should().BeEmpty();
    }

    [Fact]
    public void NonTriggerOrBlankL_NoFinding()
    {
        Run(Check(), Aq(Question(Answer("A-01", 11, "No", null), Answer("A-02", 12, null, null))))
            .Should().BeEmpty();
    }

    [Fact]
    public void TriggerMatch_IsTrimmedAndCaseSensitive()
    {
        Run(Check(), Aq(Question(Answer("A-01", 11, " Yes ", null)))).Should().ContainSingle();
        Run(Check(), Aq(Question(Answer("A-01", 11, "yes", null)))).Should().BeEmpty();
    }

    [Fact]
    public void MultipleAnswers_EmitOnePerOffendingAnswer()
    {
        var q = Question(Answer("A-01", 11, "Yes", null), Answer("A-02", 12, "Yes", "ok"), Answer("A-03", 13, "Yes", null));

        Run(Check(), Aq(q)).Select(f => f.CellAddresses).Should().Equal("M11", "M13");
    }

    [Fact]
    public void AddedInResponse_IsEvaluated_MalformedKeyRowIsSkipped()
    {
        var q = Question(Answer("A-01", 11, "Yes", null));

        Run(Check(), Aq(q, WithinYearJoin.AddedInResponse)).Should().ContainSingle();
        Run(Check(), Aq(q, WithinYearJoin.NotEvaluatedMalformedKey)).Should().BeEmpty();
    }

    [Fact]
    public void Descriptor_IsRoleTemplated()
    {
        Check().Descriptors.Should().ContainSingle()
            .Which.Id.Should().Be("input-cell.material-change-explanation.conditionally-required-missing");
    }
}
