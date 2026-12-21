using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.RiskLevelExposureValidation;
using Xunit;
using static ItrqTool.Tasks.Tests.RiskLevelExposureValidation.RleTestData;

namespace ItrqTool.Tasks.Tests.RiskLevelExposureValidation;

public sealed class RleAlignerAndChecksTests
{
    private const string Security = "IT security risk";
    private const string Change = "IT change risk";

    [Fact]
    public void Align_JoinsTemplateAndPreviousByDomainName()
    {
        var current  = new[] { Question(Security, row: 4), Question(Change, row: 6) };
        var template = new[] { Question(Security, row: 4, answer: null), Question(Change, row: 6, answer: null) };
        var previous = new[] { Question(Change, row: 4, answer: "1") };   // other year: other rows, one domain

        var a = RleAligner.Align(current, template, previous);

        a.MalformedKeys.Should().BeEmpty();
        a.WithinYearRemoved.Should().BeEmpty();
        a.Aligned.Select(x => (x.Current.Domain, x.WithinYear, x.TemplateMatch!.RowNumber, x.CrossYear))
            .Should().Equal(
                (Security, WithinYearJoin.JoinedByXrefId, 4, CrossYearOutcome.Neither),
                (Change,   WithinYearJoin.JoinedByXrefId, 6, CrossYearOutcome.Agree));
        a.Aligned[1].PreviousMatch!.Answer.Should().Be("1");
        a.Aligned[0].PreviousMatch.Should().BeNull();
    }

    private static IReadOnlyList<ValidationFinding> RunChanged(RleQuestion current, RleQuestion? previous)
    {
        var check = new RleAnswerChangedCell("G");
        var alignment = RleAligner.Align([current], [current], previous is null ? [] : [previous]);
        return check.Run(alignment, new FindingEmitter(
            new Dictionary<string, FindingEvaluation>(), new FindingCatalogue(check.Descriptors)));
    }

    [Fact]
    public void AnswerChanged_DifferentRiskLevel_IsInformationAtTheAnswerCell()
    {
        var findings = RunChanged(Question(Security, row: 4, answer: "3"), Question(Security, row: 8, answer: "2"));

        findings.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Check = ValidationCheck.Deviation,
            Evaluation = FindingEvaluation.Information,
            CellAddresses = "G4",
            QuestionText = Security,
            ProvidedBy = "Unit-A",
            CheckResult = "Answer at G4 changed from 2 (previous year) to 3.",
        });
    }

    [Theory]
    [InlineData("2", "2")]
    [InlineData(" 2", "2 ")]
    [InlineData(null, "2")]
    [InlineData("2", null)]
    public void AnswerChanged_SameOrBlank_IsNotReported(string? current, string? previous) =>
        RunChanged(Question(Security, answer: current), Question(Security, answer: previous)).Should().BeEmpty();

    [Fact]
    public void AnswerChanged_DomainMissingInPreviousYear_IsNotReported() =>
        RunChanged(Question(Security, answer: "4"), previous: null).Should().BeEmpty();

    [Fact]
    public void DomainPrefixedCheck_PrefixesEachMessageWithItsDomain_AndChangesNothingElse()
    {
        var inner = new RleAnswerChangedCell("G");
        var check = new RleDomainPrefixedCheck(inner);
        var current  = new[] { Question(Security, row: 4, answer: "3"), Question(Change, row: 6, answer: "4") };
        var previous = new[] { Question(Security, row: 4, answer: "2"), Question(Change, row: 6, answer: "1") };
        var alignment = RleAligner.Align(current, current, previous);
        var emitter = new FindingEmitter(
            new Dictionary<string, FindingEvaluation>(), new FindingCatalogue(check.Descriptors));

        var plain    = inner.Run(alignment, emitter);
        var prefixed = check.Run(alignment, emitter);

        check.Descriptors.Should().BeSameAs(inner.Descriptors);
        prefixed.Should().Equal(
            plain[0] with { CheckResult = "IT security risk: Answer at G4 changed from 2 (previous year) to 3." },
            plain[1] with { CheckResult = "IT change risk: Answer at G6 changed from 1 (previous year) to 4." });
    }

    [Fact]
    public void Profile_Catalogue_IsExactlyTheRleIds()
    {
        var profile = RleV01Profile.Build(Structure());

        profile.BaselineDescriptors.Concat(profile.Extensions.SelectMany(e => e.Descriptors))
            .Select(d => (d.Id, d.DefaultEvaluation))
            .Should().Equal(
                ("structure.domain-header-mismatch", FindingEvaluation.Fatal),
                ("input-cell.answer.missing", FindingEvaluation.Error),
                ("input-cell.answer.not-conformant", FindingEvaluation.Error),
                ("input-cell.answer.dv-vocabulary-unresolvable", FindingEvaluation.Error),
                ("constraint.answer.validation-rule-changed", FindingEvaluation.Error),
                ("input-cell.explanation.missing", FindingEvaluation.Error),
                ("cross-year.answer-changed", FindingEvaluation.Information));
        profile.SheetName.Should().Be("IT Risk Level Assessment");
        profile.HaltOnMalformedKeys.Should().BeFalse();
    }

    [Fact]
    public void DomainHeaderGate_ReportsEveryMismatchInWorkbookOrder()
    {
        var findings = RleDomainHeaderGate.Verify(
            [new RleDomainHeaderMismatch(3, "D", Security, null)],
            [],
            [new RleDomainHeaderMismatch(5, "D", Change, "IT changes")],
            new Dictionary<string, FindingEvaluation>());

        findings.Select(f => (f.CellAddresses, f.Evaluation, f.Check)).Should().Equal(
            ("D3", FindingEvaluation.Fatal, ValidationCheck.Structure),
            ("D5", FindingEvaluation.Fatal, ValidationCheck.Structure));
        findings[0].CheckResult.Should().Be(
            "Domain name in the current response at D3 does not match; its answers cannot be attributed to the domain." +
            "\nExpected: IT\u00B7security\u00B7risk\nActual: (empty)");
        findings[1].CheckResult.Should().StartWith("Domain name in the previous response at D5 does not match")
            .And.EndWith("\nActual: IT\u00B7changes");
    }

    [Fact]
    public void DomainHeaderGate_WhitespaceOnlyDifference_IsVisible()
    {
        // A no-break space looks like a space; the glyphs make the mismatch readable.
        var finding = RleDomainHeaderGate.Verify(
            [new RleDomainHeaderMismatch(3, "D", Security, "IT\u00A0security risk")], [], [],
            new Dictionary<string, FindingEvaluation>()).Single();

        finding.CheckResult.Should().EndWith(
            "\nExpected: IT\u00B7security\u00B7risk\nActual: IT\u00B0security\u00B7risk");
    }
}
