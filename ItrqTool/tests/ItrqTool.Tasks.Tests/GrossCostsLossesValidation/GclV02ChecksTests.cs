using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclV02TestData;
using V01 = ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

// The GCL v02 profile run over in-memory rows (template = TemplateRows, current = a perturbed CleanRows):
// every case proves its findings as an exact set of (check, evaluation, cell), plus the messages.
public sealed class GclV02ChecksTests
{
    private static IEnumerable<(ValidationCheck, FindingEvaluation, string)> Set(IEnumerable<ValidationFinding> f) =>
        f.Select(x => (x.Check, x.Evaluation, x.CellAddresses));

    private const ValidationCheck Missing = ValidationCheck.MissingResponse;
    private const ValidationCheck Sanity = ValidationCheck.SanityCheck;
    private const FindingEvaluation Error = FindingEvaluation.Error;
    private const FindingEvaluation Warning = FindingEvaluation.Warning;

    [Fact]
    public void Catalogue_IsExactlyTheGclV02Ids()
    {
        var p = GclV02Profile.Build(Structure());

        var ids = p.BaselineDescriptors.Concat(p.Extensions.SelectMany(e => e.Descriptors))
            .Select(d => (d.Id, d.DefaultEvaluation, d.Check)).ToList();

        ids.Should().BeEquivalentTo(new[]
        {
            ("structure.label-mismatch", FindingEvaluation.Fatal, ValidationCheck.Structure),
            ("structure.row-outside-table", Warning, ValidationCheck.Structure),
            ("input-cell.reference-year.missing", Error, Missing),
            ("input-cell.year-type.missing", Error, Missing),
            ("input-cell.year-type.not-conformant", Error, ValidationCheck.InputConformance),
            ("input-cell.year-type.dv-vocabulary-unresolvable", Error, ValidationCheck.InputConformance),
            ("constraint.year-type.validation-rule-changed", Error, ValidationCheck.FrozenConstraint),
            ("input-cell.reference-period.missing", Error, Missing),
            ("input-cell.reference-period.not-conformant", Error, ValidationCheck.InputConformance),
            ("input-cell.reference-period.dv-vocabulary-unresolvable", Error, ValidationCheck.InputConformance),
            ("constraint.reference-period.validation-rule-changed", Error, ValidationCheck.FrozenConstraint),
            ("input-cell.total-gross-costs.missing", Error, Missing),
            ("input-cell.total-gross-costs.not-numeric", Error, Sanity),
            ("input-cell.total-gross-costs.negative", Error, Sanity),
            ("input-cell.total-recoveries.missing", Error, Missing),
            ("input-cell.total-recoveries.not-numeric", Error, Sanity),
            ("input-cell.total-recoveries.negative", Error, Sanity),
            ("sanity.total-gross-costs.sum-mismatch", Error, Sanity),
            ("sanity.total-recoveries.sum-mismatch", Error, Sanity),
            ("frozen-value.incident-number.changed", Error, ValidationCheck.FrozenValue),
            ("structure.incident-row-gap", Warning, ValidationCheck.Structure),
            ("constraint.submission-date.validation-rule-changed", Error, ValidationCheck.FrozenConstraint),
            ("input-cell.submission-date.missing", Error, Missing),
            ("input-cell.submission-date.not-conformant", Error, ValidationCheck.InputConformance),
            ("input-cell.submission-date.dv-vocabulary-unresolvable", Error, ValidationCheck.InputConformance),
            ("input-cell.fe-incident-reference.missing", Error, Missing),
            ("input-cell.ca-incident-reference.missing", Error, Missing),
            ("input-cell.fe-incident-reference.duplicate", Error, Sanity),
            ("input-cell.gross-costs.missing", Error, Missing),
            ("input-cell.gross-costs.not-numeric", Error, Sanity),
            ("input-cell.gross-costs.negative", Error, Sanity),
            ("input-cell.recoveries.missing", Error, Missing),
            ("input-cell.recoveries.not-numeric", Error, Sanity),
            ("input-cell.recoveries.negative", Error, Sanity),
            ("input-cell.submitting-entity-code.missing", Error, Missing),
            ("input-cell.affected-entity-lei.missing", Error, Missing),
            ("input-cell.affected-entity-lei.invalid", Warning, Sanity),
        });
    }

    [Fact]
    public void Build_WithAV01Structure_Throws() =>
        FluentActions.Invoking(() => GclV02Profile.Build(V01.Structure())).Should().Throw<ArgumentException>();

    [Fact]
    public void CleanResponse_WithOneIncidentForTwoAffectedEntities_HasNoFindings() =>
        Run(CleanRows()).Should().BeEmpty();

    [Fact]
    public void EmptyTable_WithZeroTotals_HasNoFindings() =>
        Run([.. V01.Fields("2025", "Calendar year", "Jan-Dec"), Totals(0, 0), .. Enumerable.Range(10, 4).Select(r => Incident(r))])
            .Should().BeEmpty();

    [Fact]
    public void BlankTotals_AreMissingAtTheirConfiguredCells()
    {
        var findings = Run(CleanRows().With(Totals(null, null)));

        Set(findings).Should().Equal((Missing, Error, "E7"), (Missing, Error, "F7"));
        findings.Select(f => f.QuestionText).Should().Equal("Total: grossCosts header", "Total: recoveries header");
    }

    [Fact]
    public void TotalsNotEqualToTheSum_NameTheTotalCellAndTheAmountColumn()
    {
        var findings = Run(CleanRows().With(Totals(17.51, 3.004)));

        Set(findings).Should().Equal((Sanity, Error, "E7"));
        findings[0].CheckResult.Should().Be(
            "Total at E7 (17.51) does not equal the sum of the incident rows F10:F13 (17.5).");
        findings[0].QuestionText.Should().Be("Total: grossCosts header");
    }

    [Fact]
    public void NonNumericAndNegativeTotals_AreReportedAtTheirCells()
    {
        var findings = Run(CleanRows().With(V01.TotalsOf(V01.Cell("E", 7, "17,5"), V01.Amount("F", 7, -3))));

        Set(findings).Should().Equal((Sanity, Error, "E7"), (Sanity, Error, "F7"), (Sanity, Error, "F7"));
        findings.Select(f => f.CheckResult).Should().Equal(
            "Value '17,5' at E7 is not a number.",
            "Value -3 at F7 is below 0.",
            "Total at F7 (-3) does not equal the sum of the incident rows G10:G13 (3).");
    }

    [Fact]
    public void ANewColumnAloneMarksTheRowUsed_AndEveryOtherCellIsMissing()
    {
        var findings = Run(CleanRows().With(Incident(13, lei: Lei1)));

        Set(findings).Should().Equal(
            (Missing, Error, "C13"), (Missing, Error, "D13"), (Missing, Error, "E13"),
            (Missing, Error, "F13"), (Missing, Error, "G13"), (Missing, Error, "H13"));
        findings.Select(f => f.QuestionText).Should().Equal(
            "submissionDate header", "feIncidentReference header", "caIncidentReference header",
            "grossCosts header", "recoveries header", "submittingEntityCode header");
    }

    [Fact]
    public void BlankIdsInAUsedRow_AreMissing()
    {
        var findings = Run(CleanRows().With(
            Incident(12, date: V01.DateCell(12, new DateTime(2025, 9, 12)), feRef: "INC-2", caRef: "<CA ref>",
                gross: V01.Amount("F", 12, 5.25), recoveries: V01.Amount("G", 12, 0), submitter: null, lei: null)));

        Set(findings).Should().Equal((Missing, Error, "E12"), (Missing, Error, "H12"), (Missing, Error, "I12"));
        findings[0].CheckResult.Should().Be("Missing data: the placeholder '<CA ref>' was not replaced.");
    }

    [Fact]
    public void SameReferenceAndSameEntity_IsADuplicate_CaseAndSpacesIgnored()
    {
        var findings = Run(CleanRows().With(Filled(11, " inc-1 ", Lei1.ToLowerInvariant() + " ", 2, 1)));

        Set(findings).Should().Equal((Sanity, Error, "D11"));
        findings[0].CheckResult.Should().Be(
            $"Incident reference 'inc-1' for affected entity '{Lei1.ToLowerInvariant()}' at D11 is already listed in row 10.");
        findings[0].QuestionText.Should().Be("feIncidentReference header");
    }

    [Fact]
    public void SameReferenceForADifferentEntity_AndSameEntityForAnotherIncident_AreNoDuplicates() =>
        Run(CleanRows().With(Filled(12, "INC-2", Lei1, 5.25, 0))).Should().BeEmpty();

    [Fact]
    public void DuplicateCheck_SkipsRowsMissingTheReferenceOrTheLei()
    {
        var findings = Run(CleanRows().With(Filled(11, "INC-1", "<LEI>", 2, 1)));

        Set(findings).Should().Equal((Missing, Error, "I11"));
    }

    [Theory]
    [InlineData(Lei2)]
    [InlineData("testlei0000000000232")]
    [InlineData("  TESTLEI0000000000232 ")]
    public void WellFormedLei_PassesTheFormatCheck(string lei) =>
        GclLeiFormatCheck.Problem(lei.Trim()).Should().BeNull();

    [Theory]
    [InlineData("TESTLEI000000000013", "has 19 characters; an LEI has 20")]
    [InlineData("TESTLEI00000000001355", "has 21 characters; an LEI has 20")]
    [InlineData("TESTLEI-000000000135", "holds characters other than the letters A–Z and the digits 0–9")]
    [InlineData(BadChecksumLei, "fails the check digits (ISO 17442, MOD 97-10)")]
    [InlineData("TESTLEI00000000001A5", "fails the check digits (ISO 17442, MOD 97-10)")]
    public void MalformedLei_NamesWhatIsWrong(string lei, string expected) =>
        GclLeiFormatCheck.Problem(lei).Should().Be(expected);

    [Fact]
    public void MalformedLei_InAUsedRow_IsAWarning()
    {
        var findings = Run(CleanRows().With(Filled(12, "INC-2", BadChecksumLei, 5.25, 0)));

        Set(findings).Should().Equal((Sanity, Warning, "I12"));
        findings[0].CheckResult.Should().Be(
            $"LEI '{BadChecksumLei}' at I12 fails the check digits (ISO 17442, MOD 97-10).");
        findings[0].QuestionText.Should().Be("affectedEntityLei header");
    }

    [Fact]
    public void SubmittingEntityCode_HasNoFormatCheck() =>
        Run(CleanRows().With(Filled(12, "INC-2", Lei3, 5.25, 0, submitter: "EUID DE123"))).Should().BeEmpty();

    [Fact]
    public void SeverityOverride_TargetsTheNewIds()
    {
        var findings = Run(CleanRows().With(Filled(12, "INC-2", BadChecksumLei, 5.25, 0)),
            overrides: new Dictionary<string, FindingEvaluation> { [GclLeiFormatCheck.InvalidId] = FindingEvaluation.Error });

        findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Error);
    }
}
