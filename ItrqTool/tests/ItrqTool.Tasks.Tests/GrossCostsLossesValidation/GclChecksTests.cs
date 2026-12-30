using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

// The GCL v01 profile run over in-memory rows (template = TemplateRows, current = a perturbed
// CleanRows): every case proves its findings as an exact set of (check, evaluation, cell), plus the
// messages the users read.
public sealed class GclChecksTests
{
    private static IEnumerable<(ValidationCheck, FindingEvaluation, string)> Set(IEnumerable<ValidationFinding> f) =>
        f.Select(x => (x.Check, x.Evaluation, x.CellAddresses));

    private const ValidationCheck Missing = ValidationCheck.MissingResponse;
    private const ValidationCheck Sanity = ValidationCheck.SanityCheck;
    private const FindingEvaluation Error = FindingEvaluation.Error;

    [Fact]
    public void Catalogue_IsExactlyTheGclV01Ids()
    {
        var p = GclV01Profile.Build(Structure());

        var ids = p.BaselineDescriptors.Concat(p.Extensions.SelectMany(e => e.Descriptors))
            .Select(d => (d.Id, d.DefaultEvaluation, d.Check)).ToList();

        ids.Should().BeEquivalentTo(new[]
        {
            ("structure.label-mismatch", FindingEvaluation.Fatal, ValidationCheck.Structure),
            ("structure.row-outside-table", FindingEvaluation.Warning, ValidationCheck.Structure),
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
            ("structure.incident-row-gap", FindingEvaluation.Warning, ValidationCheck.Structure),
            ("constraint.submission-date.validation-rule-changed", Error, ValidationCheck.FrozenConstraint),
            ("input-cell.submission-date.missing", Error, Missing),
            ("input-cell.submission-date.not-conformant", Error, ValidationCheck.InputConformance),
            ("input-cell.submission-date.dv-vocabulary-unresolvable", Error, ValidationCheck.InputConformance),
            ("input-cell.incident-reference.missing", Error, Missing),
            ("input-cell.incident-reference.duplicate", Error, Sanity),
            ("input-cell.gross-costs.missing", Error, Missing),
            ("input-cell.gross-costs.not-numeric", Error, Sanity),
            ("input-cell.gross-costs.negative", Error, Sanity),
            ("input-cell.recoveries.missing", Error, Missing),
            ("input-cell.recoveries.not-numeric", Error, Sanity),
            ("input-cell.recoveries.negative", Error, Sanity),
        });
    }

    [Fact]
    public void Align_JoinsEveryRowToTheTemplateByKey_WithoutCrossYear()
    {
        var a = GclAligner.Align(CleanRows(), TemplateRows());

        a.MalformedKeys.Should().BeEmpty();
        a.WithinYearRemoved.Should().BeEmpty();
        a.Aligned.Should().HaveCount(8).And.OnlyContain(x =>
            x.WithinYear == WithinYearJoin.JoinedByXrefId && x.CrossYear == CrossYearOutcome.Neither &&
            x.TemplateMatch!.Key == x.Current.Key && x.PreviousMatch == null);
    }

    [Fact]
    public void CleanResponse_HasNoFindings() => Run(CleanRows()).Should().BeEmpty();

    [Fact]
    public void EmptyTable_WithZeroTotals_HasNoFindings() =>
        Run([.. Fields("2025", "Calendar year", "Jan-Dec"), Totals(0, 0), .. Enumerable.Range(10, 4).Select(r => Incident(r))])
            .Should().BeEmpty();

    [Fact]
    public void ZeroAmountsInAUsedRow_AreValues_NotMissing() =>
        Run(CleanRows().With(Totals(10.25, 0), Filled(10, "INC-1", 10.25, 0), Filled(11, "INC-2", 0, 0)))
            .Should().BeEmpty();

    [Fact]
    public void BlankFieldsAndTotals_AreMissingData()
    {
        var findings = Run([.. Fields(null, null, null), Totals(null, null), .. CleanRows().Skip(4)]);

        Set(findings).Should().Equal(
            (Missing, Error, "C3"), (Missing, Error, "C4"), (Missing, Error, "C5"),
            (Missing, Error, "E7"), (Missing, Error, "F7"));
        findings.Should().OnlyContain(f => f.CheckResult == "Missing data." && f.RequestedData == "N/A");
        findings[3].QuestionText.Should().Be("Total: grossCosts header");
    }

    [Fact]
    public void Placeholders_AreMissingData_NamingThePlaceholder()
    {
        var findings = Run(CleanRows().With(
            Field("referenceYear", 3, "Reference year", Cell("C", 3, "<tbd>")),
            TotalsOf(Cell("E", 7, "< Total gross costs and losses > "), Amount("F", 7, 2)),
            Incident(11, date: DateCell(11, new DateTime(2025, 3, 11)), reference: "INC-2",
                gross: Cell("E", 11, "n/a>"), recoveries: Amount("F", 11, 0))));

        Set(findings).Should().Equal((Missing, Error, "C3"), (Missing, Error, "E7"), (Missing, Error, "E11"));
        findings.Select(f => f.CheckResult).Should().Equal(
            "Missing data: the placeholder '<tbd>' was not replaced.",
            "Missing data: the placeholder '< Total gross costs and losses >' was not replaced.",
            "Missing data: the placeholder 'n/a>' was not replaced.");
        findings[2].Should().BeEquivalentTo(new { QuestionNumber = "2", QuestionText = "grossCosts header" });
    }

    [Fact]
    public void FieldsOutsideTheirList_AreNotConformant_NamingTheTemplateRule()
    {
        var findings = Run(CleanRows().With(Fields("2025", "Fiscal year", "Aug-Jul").Skip(1).ToArray()));

        Set(findings).Should().Equal(
            (ValidationCheck.InputConformance, Error, "C4"), (ValidationCheck.InputConformance, Error, "C5"));
        findings[0].CheckResult.Should().Be(
            "Value 'Fiscal year' at C4 is not allowed by the data-validation rule: List: Calendar year | Accounting year.");
        findings[1].CheckResult.Should().Be(
            "Value 'Aug-Jul' at C5 is not allowed by the data-validation rule: List: Jan-Dec | Feb-Jan | Dec-Nov.");
    }

    [Fact]
    public void ChangedFieldDv_IsRuleChanged()
    {
        var findings = Run(CleanRows().With(
            Fields("2025", "Calendar year", "Jan-Dec", periodList: "\"Jan-Dec,Aug-Jul\"").Skip(2).ToArray()));

        Set(findings).Should().Equal((ValidationCheck.FrozenConstraint, Error, "C5"));
        findings[0].CheckResult.Should().StartWith("Data-validation rule at C5 differs from the template. Expected (template):");
    }

    [Fact]
    public void BlankCellsInAUsedRow_AreMissing_AndTheSumIsSkipped()
    {
        var findings = Run(CleanRows().With(Incident(11, gross: Amount("E", 11, 5.25))));

        Set(findings).Should().Equal(
            (Missing, Error, "C11"), (Missing, Error, "D11"), (Missing, Error, "F11"));
    }

    [Fact]
    public void NonNumericAndNegativeAmounts_AreReported()
    {
        var findings = Run(CleanRows().With(
            TotalsOf(Cell("E", 7, "15,5"), Amount("F", 7, -2)),
            Incident(10, date: DateCell(10, new DateTime(2025, 3, 10)), reference: "INC-1",
                gross: Cell("E", 10, "ten"), recoveries: Amount("F", 10, -2))));

        Set(findings).Should().Equal(
            (Sanity, Error, "E7"), (Sanity, Error, "F7"), (Sanity, Error, "E10"), (Sanity, Error, "F10"));
        findings.Select(f => f.CheckResult).Should().Equal(
            "Value '15,5' at E7 is not a number.",
            "Value -2 at F7 is below 0.",
            "Value 'ten' at E10 is not a number.",
            "Value -2 at F10 is below 0.");
    }

    [Fact]
    public void TotalsNotEqualToTheSum_AreSumMismatches()
    {
        var findings = Run(CleanRows().With(Totals(15.51, 2.004)));

        Set(findings).Should().Equal((Sanity, Error, "E7"));
        findings[0].CheckResult.Should().Be(
            "Total at E7 (15.51) does not equal the sum of the incident rows E10:E13 (15.5).");
        findings[0].QuestionText.Should().Be("Total: grossCosts header");
    }

    [Fact]
    public void DuplicateReference_IsReportedAtTheLaterRow()
    {
        var findings = Run(CleanRows().With(Filled(11, " inc-1 ", 5.25, 0)));

        Set(findings).Should().Equal((Sanity, Error, "D11"));
        findings[0].CheckResult.Should().Be("Incident reference 'inc-1' at D11 is already used at D10.");
    }

    [Fact]
    public void UsedRowAfterEmptyRows_IsAGapWarning()
    {
        var findings = Run(CleanRows().With(Incident(10), Incident(11), Filled(13, "INC-3", 15.5, 2)));

        Set(findings).Should().Equal((ValidationCheck.Structure, FindingEvaluation.Warning, "B13"));
        findings[0].CheckResult.Should().Be("Incident row 13 follows empty table rows 10–12.");
        findings[0].QuestionNumber.Should().Be("4");
    }

    [Fact]
    public void RenumberedOrEmptiedIncidentNumbers_AreOneFrozenValueErrorPerBlock()
    {
        var findings = Run(CleanRows().With(Incident(12, number: "7"), Incident(13, number: "")));

        Set(findings).Should().Equal((ValidationCheck.FrozenValue, Error, "B12:B13"));
        findings[0].QuestionNumber.Should().Be("3–4");
        findings[0].CheckResult.Should().Be(
            "The incident numbers in B12:B13 (2 rows) differ from the template. B12: 7 instead of 3; B13: (empty) instead of 4.");
    }

    [Fact]
    public void DateDvChangedOnAnUnusedRow_AndATextDate_AreReported()
    {
        var findings = Run(CleanRows().With(
            Incident(13) with { Cells = Incident(13).Cells.ToDictionary(kv => kv.Key, kv => kv.Key == "C" ? Cell("C", 13) : kv.Value) },
            Incident(10, date: Cell("C", 10, "soon", "soon", "Date", "GreaterThan", "1"), reference: "INC-1",
                gross: Amount("E", 10, 10.25), recoveries: Amount("F", 10, 2))));

        Set(findings).Should().Equal(
            (ValidationCheck.FrozenConstraint, Error, "C13"), (ValidationCheck.InputConformance, Error, "C10"));
        findings[1].QuestionText.Should().Be("submissionDate header");
    }

    [Fact]
    public void SeverityOverride_ChangesTheEvaluation()
    {
        var findings = Run(CleanRows().With(Incident(10), Incident(11), Filled(13, "INC-3", 15.5, 2)),
            overrides: new Dictionary<string, FindingEvaluation> { ["structure.incident-row-gap"] = FindingEvaluation.Information });

        findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Information);
    }

    [Fact]
    public void LabelGate_EmitsOneFatalPerMismatch_CurrentThenTemplate()
    {
        var findings = GclLabelGate.Verify(
            [new GclLabelMismatch("B4", "Year type", "Year\u00a0type")],
            [new GclLabelMismatch("D7", "Total", null)],
            new Dictionary<string, FindingEvaluation>());

        Set(findings).Should().Equal(
            (ValidationCheck.Structure, FindingEvaluation.Fatal, "B4"), (ValidationCheck.Structure, FindingEvaluation.Fatal, "D7"));
        findings[0].CheckResult.Should().StartWith(
            "Label in the current response at B4 does not match; the value next to it cannot be attributed to the field.\nExpected: Year");
        findings[1].CheckResult.Should().Contain("the empty template at D7").And.EndWith("\nActual: (empty)");
        findings.Should().OnlyContain(f => f.RequestedData == "N/A");
    }

    [Fact]
    public void RowOutsideTable_IsOneWarningPerRow()
    {
        var findings = GclRowOutsideTableCheck.Emit(
            [new GclRowOutsideTable(14, ["D14", "E14"])], 13, new Dictionary<string, FindingEvaluation>());

        findings.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Check = ValidationCheck.Structure,
            Evaluation = FindingEvaluation.Warning,
            CellAddresses = "D14, E14",
            RequestedData = "N/A",
            CheckResult = "Row 14 is below the incident table (last row 13) and holds content (D14, E14); it is not validated.",
        });
    }

    // More digits than the conversion to decimal keeps: compared as doubles.
    [Fact]
    public void VeryLargeAmounts_AreAddedExactly() =>
        Run(CleanRows().With(Totals(100000000000000.5, 0),
                Filled(10, "INC-1", 50000000000000.25, 0), Filled(11, "INC-2", 50000000000000.25, 0)))
            .Should().BeEmpty();

    [Fact]
    public void NumbersFarOutOfRange_AreListed()
    {
        var findings = Run(CleanRows().With(Enumerable.Range(10, 4)
            .Select(r => Incident(r, number: (long.MinValue + r - 9).ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray()));

        findings.Should().ContainSingle(f => f.Check == ValidationCheck.FrozenValue)
            .Which.CheckResult.Should().Contain("B10: -9223372036854775807 instead of 1;");
    }
}
