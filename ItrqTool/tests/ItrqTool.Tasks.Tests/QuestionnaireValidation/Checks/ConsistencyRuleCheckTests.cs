using System.Text.Json;
using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.WorksheetStructure;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Checks;

public sealed class ConsistencyRuleCheckTests
{
    private const string Violated     = "sanity.consistency-rule.violated";
    private const string ZeroMismatch = "sanity.consistency-rule.zero-mismatch";
    private const string NotEvaluable = "sanity.consistency-rule.not-evaluable";

    // One question with one answer; its number is the row, e.g. row 1 → cell H1, question "1", provider "Unit 1".
    private sealed record Question(int RowNumber, string? XrefId, string? Value, object? Native, string? Number, string? ProvidedBy)
        : IAlignmentIdentity
    {
        public string OriginalText => $"Text of {XrefId}";
        public string QuestionText => OriginalText;
        public string SectionName => "Section";
        public string? QuestionNumber => Number;
    }

    private static Question Q(string id, int row, string? value, object? native = null, string? number = "", string? providedBy = "") =>
        new(row, id, value, native, number == "" ? $"{row}" : number, providedBy == "" ? $"Unit {row}" : providedBy);

    private static Question Q(string id, int row, double value) =>
        Q(id, row, value.ToString(System.Globalization.CultureInfo.InvariantCulture), value);

    private static ConsistencyRuleList Rules(string left, string relation, string right, string extra = "") =>
        ConsistencyRuleList.Load($$"""
            { "questionnaire": "rlq", "version": "v02", "comment": "FILE-COMMENT",
              "rules": [ { "left": "{{left}}", "relation": "{{relation}}", "right": "{{right}}", "comment": "RULE-COMMENT"{{extra}} } ] }
            """, new WorksheetSchemaRef("rlq", "v02"));

    private static IReadOnlyList<ValidationFinding> Run(
        ConsistencyRuleList rules, IEnumerable<Question> questions, IReadOnlyDictionary<string, FindingEvaluation>? overrides = null,
        WithinYearJoin join = WithinYearJoin.JoinedByXrefId)
    {
        var check = new ConsistencyRuleCheck<Question>(rules, q =>
            [new ConsistencyAnswerView(q.XrefId!, $"H{q.RowNumber}", q.Value, q.Native, q.QuestionNumber, q.ProvidedBy)]);
        var aligned = questions.Select(q => new AlignedQuestion<Question>(
            q, join, TemplateMatch: null, RowShifted: false, TextMismatched: false,
            CrossYearOutcome.Neither, null, null, null, null)).ToList();
        return check.Run(
            new AlignmentResult<Question>(aligned, [], []),
            new FindingEmitter(overrides ?? new Dictionary<string, FindingEvaluation>(), new FindingCatalogue(check.Descriptors), "n/a"));
    }

    [Fact]
    public void ViolatedRule_IsOneFindingAboutBothCells()
    {
        var finding = Run(Rules("[A]", ">=", "[B]", """, "reason": "B is part of A" """), [Q("A", 19, 5), Q("B", 20, 7)])
            .Should().ContainSingle().Subject;

        finding.Should().Be(new ValidationFinding(
            ValidationCheck.SanityCheck, FindingEvaluation.Error, "H19; H20", "19; 20",
            "Relation between several answers (see check result)", "n/a", "Unit 19; Unit 20",
            "H19 (5) must be greater than or equal to H20 (7). Reason: B is part of A"));
    }

    [Theory]
    [InlineData(">=", 7, 7, true)]
    [InlineData(">=", 8, 7, true)]
    [InlineData(">=", 6, 7, false)]
    [InlineData("<=", 7, 7, true)]
    [InlineData("<=", 6, 7, true)]
    [InlineData("<=", 8, 7, false)]
    [InlineData("=", 7, 7, true)]
    [InlineData("=", 6, 7, false)]
    [InlineData("=", 8, 7, false)]
    [InlineData("!=", 7, 7, false)]
    [InlineData("!=", 6, 7, true)]
    [InlineData("bothZeroOrNeither", 0, 0, true)]
    [InlineData("bothZeroOrNeither", 3, 9, true)]
    [InlineData("bothZeroOrNeither", 0, 9, false)]
    [InlineData("bothZeroOrNeither", 3, 0, false)]
    // Default tolerance 0.005: a difference of exactly 0.005 still counts as equal, whatever the rounding of doubles.
    [InlineData("=", 100.005, 100, true)]
    [InlineData("=", 8.3, 8.295, true)]
    [InlineData("=", 1000000000.005, 1000000000, true)]
    [InlineData("=", 100.006, 100, false)]
    [InlineData("!=", 100.005, 100, false)]
    [InlineData("!=", 100.006, 100, true)]
    [InlineData(">=", 99.995, 100, true)]
    [InlineData(">=", 99.994, 100, false)]
    [InlineData("<=", 100.005, 100, true)]
    [InlineData("<=", 100.006, 100, false)]
    public void Relations(string relation, double left, double right, bool met) =>
        Run(Rules("[A]", relation, "[B]"), [Q("A", 1, left), Q("B", 2, right)]).Should().HaveCount(met ? 0 : 1);

    [Theory]
    [InlineData("0", 100.001, false)]
    [InlineData("0", 100, true)]
    [InlineData("0.5", 100.5, true)]
    [InlineData("0.5", 100.51, false)]
    public void OwnTolerance_ReplacesTheDefault(string tolerance, double left, bool met) =>
        Run(Rules("[A]", "=", "[B]", $", \"tolerance\": {tolerance}"), [Q("A", 1, left), Q("B", 2, 100)])
            .Should().HaveCount(met ? 0 : 1);

    [Theory]
    [InlineData("[A]", ">=", "[B] + [C]", "H1 (5) must be greater than or equal to H2 (4) + H3 (3) = 7.")]
    [InlineData("[A] - [B]", "=", "[C]", "H1 (5) - H2 (4) = 1 must be equal to H3 (3).")]
    [InlineData("[A] + [B]", "<=", "[C] * 2", "H1 (5) + H2 (4) = 9 must be less than or equal to H3 (3) * 2 = 6.")]
    [InlineData("[B] - 1", "!=", "[C]", "H2 (4) - 1 = 3 must not be equal to H3 (3).")]
    [InlineData("[A] - [A]", "bothZeroOrNeither", "[B]", "H1 (5) - H1 (5) = 0 and H2 (4) must either both be 0 or both be different from 0.")]
    [InlineData("[A] / [C]", "<=", "1", "H1 (5) / H3 (3) = 1.6666666667 must be less than or equal to 1.")]
    public void Calculations_OnEitherOrBothSides_AreShownWithTheirResult(string left, string relation, string right, string expected) =>
        Run(Rules(left, relation, right), [Q("A", 1, 5), Q("B", 2, 4), Q("C", 3, 3)])
            .Should().ContainSingle().Which.CheckResult.Should().Be(expected);

    [Fact]
    public void ZeroMismatch_HasItsOwnFindingId()
    {
        var overrides = new Dictionary<string, FindingEvaluation> { [ZeroMismatch] = FindingEvaluation.Warning };
        Run(Rules("[A]", "bothZeroOrNeither", "[B]"), [Q("A", 1, 0), Q("B", 2, 4)], overrides)
            .Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Warning);
    }

    [Fact]
    public void DivisionByZero_IsReportedAsNotEvaluable_WithoutTheRulesSeverity()
    {
        var finding = Run(Rules("[A] / [B]", "<=", "1", """, "severity": "Fatal" """), [Q("A", 1, 5), Q("B", 2, 0)])
            .Should().ContainSingle().Subject;

        finding.Evaluation.Should().Be(FindingEvaluation.Information);
        finding.CellAddresses.Should().Be("H1; H2");
        finding.CheckResult.Should().Be(
            "The rule could not be evaluated because it divides by zero: H1 (5) / H2 (0) must be less than or equal to 1.");
    }

    // ── severity: the rule's own, then severityOverrides, then Error ──

    [Theory]
    [InlineData(null, null, FindingEvaluation.Error)]
    [InlineData(null, FindingEvaluation.Warning, FindingEvaluation.Warning)]
    [InlineData("Information", null, FindingEvaluation.Information)]
    [InlineData("Information", FindingEvaluation.Warning, FindingEvaluation.Information)]
    public void Severity_MostSpecificWins(string? own, FindingEvaluation? overridden, FindingEvaluation expected)
    {
        var overrides = new Dictionary<string, FindingEvaluation>();
        if (overridden is { } o) overrides[Violated] = o;

        Run(Rules("[A]", ">=", "[B]", own is null ? "" : $", \"severity\": \"{own}\""), [Q("A", 1, 5), Q("B", 2, 7)], overrides)
            .Should().ContainSingle().Which.Evaluation.Should().Be(expected);
    }

    // ── answers ──

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("unknown")]
    [InlineData("9,1")]          // not read as 91
    [InlineData("1,000")]
    [InlineData("NaN")]
    public void AnswerWithoutANumber_SkipsTheRule(string? value) =>
        Run(Rules("[A]", ">=", "[B]"), [Q("A", 1, 5), Q("B", 2, value)]).Should().BeEmpty();

    [Fact]
    public void AnswerMissingFromTheResponse_SkipsTheRule() =>
        Run(Rules("[A]", ">=", "[B] + [C]"), [Q("A", 1, 5), Q("B", 2, 7)]).Should().BeEmpty();

    [Fact]
    public void QuestionWithAnUnusableId_IsNotUsed() =>
        Run(Rules("[A]", ">=", "[B]"), [Q("A", 1, 5), Q("B", 2, 7)], join: WithinYearJoin.NotEvaluatedMalformedKey).Should().BeEmpty();

    [Fact]
    public void NativeNumber_WinsOverTheText()
    {
        // "9,1" as a de-AT machine shows the cell 9.1.
        Run(Rules("[A]", ">=", "[B]"), [Q("A", 1, 10), Q("B", 2, "9,1", 9.1)]).Should().BeEmpty();
        Run(Rules("[A]", ">=", "[B]"), [Q("A", 1, 9), Q("B", 2, "9,1", 9.1)])
            .Should().ContainSingle().Which.CheckResult.Should().Be("H1 (9) must be greater than or equal to H2 (9.1).");
    }

    [Fact]
    public void TextNumber_IsUsedWithoutANative() =>
        Run(Rules("[A]", ">=", "[B]"), [Q("A", 1, "5"), Q("B", 2, " 7.5 ")]).Should().ContainSingle();

    // ── lists ──

    [Fact]
    public void Lists_FollowTheRule_EqualOnesOnce_BlanksLeftOut()
    {
        var finding = Run(Rules("[C]", ">=", "[A] + [B] + [C]"),
        [
            Q("A", 11, "1", 1.0, number: "7", providedBy: "HR"),
            Q("B", 12, "2", 2.0, number: "7", providedBy: null),
            Q("C", 13, "3", 3.0, number: "7a", providedBy: "HR"),
        ]).Should().ContainSingle().Subject;

        finding.CellAddresses.Should().Be("H13; H11; H12");
        finding.QuestionNumber.Should().Be("7a; 7");
        finding.ProvidedBy.Should().Be("HR");
    }

    [Fact]
    public void NoNumberAndNoProvider_StayEmpty()
    {
        var finding = Run(Rules("[A]", ">=", "[B]"),
            [Q("A", 1, "1", 1.0, number: null, providedBy: " "), Q("B", 2, "2", 2.0, number: null, providedBy: null)])
            .Should().ContainSingle().Subject;

        finding.QuestionNumber.Should().BeNull();
        finding.ProvidedBy.Should().BeNull();
    }

    [Fact]
    public void Comments_AreNeverShown() =>
        JsonSerializer.Serialize(Run(Rules("[A]", ">=", "[B]"), [Q("A", 1, 5), Q("B", 2, 7)])).Should().NotContain("COMMENT");

    [Fact]
    public void EveryViolatedRule_IsReported_InFileOrder()
    {
        var rules = ConsistencyRuleList.Load("""
            { "questionnaire": "rlq", "version": "v02", "rules": [
              { "left": "[B]", "relation": "=",  "right": "[C]" },
              { "left": "[A]", "relation": "<=", "right": "[B]" },
              { "left": "[A]", "relation": ">=", "right": "[B]" } ] }
            """, new WorksheetSchemaRef("rlq", "v02"));

        Run(rules, [Q("A", 1, 5), Q("B", 2, 7), Q("C", 3, 8)])
            .Select(f => f.CellAddresses).Should().Equal("H2; H3", "H1; H2");
    }

    [Fact]
    public void Descriptors_AreThreeSanityChecks()
    {
        new ConsistencyRuleCheck<Question>(Rules("[A]", "=", "[B]"), _ => []).Descriptors
            .Select(d => (d.Id, d.DefaultEvaluation, d.Check)).Should().Equal(
                (Violated,     FindingEvaluation.Error,       ValidationCheck.SanityCheck),
                (ZeroMismatch, FindingEvaluation.Error,       ValidationCheck.SanityCheck),
                (NotEvaluable, FindingEvaluation.Information, ValidationCheck.SanityCheck));
    }
}
