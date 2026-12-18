using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.InformationSharingAgreementsValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using Xunit;
using static ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation.IsaTestData;

namespace ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation;

// The ISA v01 profile run over in-memory rows (template = TemplateRows, current = a perturbed
// CleanRows), plus the two checks the task appends (rows below the table, agreements not listed
// again): every case proves its findings as an exact set of (check, evaluation, cell), plus the
// messages the users read.
public sealed class IsaChecksTests
{
    private static IEnumerable<(ValidationCheck, FindingEvaluation, string)> Set(IEnumerable<ValidationFinding> f) =>
        f.Select(x => (x.Check, x.Evaluation, x.CellAddresses));

    private const ValidationCheck Missing = ValidationCheck.MissingResponse;
    private const ValidationCheck Sanity = ValidationCheck.SanityCheck;
    private const ValidationCheck Conformance = ValidationCheck.InputConformance;
    private const FindingEvaluation Error = FindingEvaluation.Error;
    private const FindingEvaluation Warning = FindingEvaluation.Warning;

    private static readonly Dictionary<string, FindingEvaluation> NoOverrides = new();

    [Fact]
    public void Catalogue_IsExactlyTheIsaV01Ids()
    {
        var p = IsaV01Profile.Build(Structure());

        var ids = p.BaselineDescriptors.Concat(p.Extensions.SelectMany(e => e.Descriptors))
            .Select(d => (d.Id, d.DefaultEvaluation, d.Check)).ToList();

        ids.Should().BeEquivalentTo(new[]
        {
            ("structure.row-outside-table", Warning, ValidationCheck.Structure),
            ("cross-year.agreement-not-listed", Warning, Missing),
            ("structure.agreement-row-gap", Warning, ValidationCheck.Structure),
            ("constraint.validation-date.validation-rule-changed", Error, ValidationCheck.FrozenConstraint),
            ("constraint.cessation-date.validation-rule-changed", Error, ValidationCheck.FrozenConstraint),
            ("input-cell.name.missing", Error, Missing),
            ("input-cell.name.duplicate", Error, Sanity),
            ("input-cell.validation-date.missing", Error, Missing),
            ("input-cell.validation-date.not-conformant", Error, Conformance),
            ("input-cell.validation-date.dv-vocabulary-unresolvable", Error, Conformance),
            ("input-cell.cessation-date.not-conformant", Error, Conformance),
            ("input-cell.cessation-date.dv-vocabulary-unresolvable", Error, Conformance),
            ("sanity.cessation-date.before-validation-date", Error, Sanity),
            ("input-cell.scope.missing", Error, Missing),
        });
    }

    [Fact]
    public void Align_JoinsEveryRowToTheTemplateByKey_WithoutCrossYear()
    {
        var a = IsaAligner.Align(CleanRows(), TemplateRows());

        a.MalformedKeys.Should().BeEmpty();
        a.WithinYearRemoved.Should().BeEmpty();
        a.Aligned.Should().HaveCount(4).And.OnlyContain(x =>
            x.WithinYear == WithinYearJoin.JoinedByXrefId && x.CrossYear == CrossYearOutcome.Neither &&
            x.TemplateMatch!.Key == x.Current.Key && x.PreviousMatch == null);
    }

    [Fact]
    public void CleanResponse_HasNoFindings() => Run(CleanRows()).Should().BeEmpty();

    [Fact]
    public void EmptyTable_HasNoFindings() => Run(TemplateRows()).Should().BeEmpty();

    [Fact]
    public void BlankRequiredCellsInAUsedRow_AreMissing_TheCessationDateIsOptional()
    {
        var findings = Run(CleanRows().With(Row(5, cessation: DateCell("D", 5, new DateTime(2025, 6, 30)))));

        Set(findings).Should().Equal((Missing, Error, "B5"), (Missing, Error, "C5"), (Missing, Error, "E5"));
        findings.Should().OnlyContain(f => f.CheckResult == "Missing data." && f.RequestedData == "N/A");
        findings.Select(f => f.QuestionText).Should().Equal("name header", "validationDate header", "scope header");
        findings.Should().OnlyContain(f => f.QuestionNumber == null);
    }

    [Fact]
    public void APlaceholder_IsMissingData_NamingIt()
    {
        var findings = Run(CleanRows().With(Row(4, "< Name >", DateCell("C", 4, new DateTime(2023, 1, 4)), scope: "x")));

        Set(findings).Should().Equal((Missing, Error, "B4"));
        findings[0].CheckResult.Should().Be("Missing data: the placeholder '< Name >' was not replaced.");
    }

    [Fact]
    public void TextDates_AreNotConformant_NamingTheTemplateRule()
    {
        var findings = Run(CleanRows().With(Row(4, "FS-ISAC",
            Cell("C", 4, "early 2023", "early 2023", "Date", "GreaterThan", "1"),
            Cell("D", 4, "31.12.2025", "31.12.2025", "Date", "GreaterThan", "1"), "Threat intel")));

        Set(findings).Should().Equal((Conformance, Error, "C4"), (Conformance, Error, "D4"));
        findings[0].CheckResult.Should().StartWith("Value 'early 2023' at C4 is not allowed by the data-validation rule:");
        findings[1].QuestionText.Should().Be("cessationDate header");
    }

    [Fact]
    public void ChangedDateDv_OnAnUnusedRow_IsRuleChanged()
    {
        var unused = Row(7, cessation: Cell("D", 7));

        var findings = Run(CleanRows().With(unused));

        Set(findings).Should().Equal((ValidationCheck.FrozenConstraint, Error, "D7"));
        findings[0].CheckResult.Should().StartWith("Data-validation rule at D7 differs from the template. Expected (template):");
    }

    [Fact]
    public void CessationBeforeValidation_IsASanityError_QuotingBothDates()
    {
        var findings = Run(CleanRows().With(Filled(5, "CERT-EU", new DateTime(2022, 12, 31))));

        Set(findings).Should().Equal((Sanity, Error, "D5"));
        findings[0].CheckResult.Should().Be(
            "The date of cessation at D5 (2022-12-31) is earlier than the date of validation at C5 (2023-01-05).");
        findings[0].QuestionText.Should().Be("cessationDate header");
    }

    [Fact]
    public void CessationOnTheValidationDay_IsNotAFinding() =>
        Run(CleanRows().With(Filled(5, "CERT-EU", new DateTime(2023, 1, 5)))).Should().BeEmpty();

    [Fact]
    public void DateOrder_UsesADateSerialStoredAsANumber_AndSkipsTextDates()
    {
        var serial = new DateTime(2022, 1, 1).ToOADate();
        var findings = Run(CleanRows().With(
            Row(4, "FS-ISAC", DateCell("C", 4, new DateTime(2023, 1, 4)),
                Cell("D", 4, serial.ToString(System.Globalization.CultureInfo.InvariantCulture), serial, "Date", "GreaterThan", "1"),
                "Threat intel"),
            Row(5, "CERT-EU", Cell("C", 5, "soon", "soon", "Date", "GreaterThan", "1"),
                DateCell("D", 5, new DateTime(2022, 1, 1)), "Scope")));

        Set(findings).Should().Equal((Conformance, Error, "C5"), (Sanity, Error, "D4"));
    }

    [Fact]
    public void DuplicateName_IsReportedAtTheLaterRow_TrimmedAndCaseInsensitive()
    {
        var findings = Run(CleanRows().With(Filled(6, " fs-isac ")));

        Set(findings).Should().Equal((Sanity, Error, "B6"));
        findings[0].CheckResult.Should().Be("Agreement name 'fs-isac' at B6 is already used at B4.");
    }

    [Fact]
    public void UsedRowAfterEmptyRows_IsAGapWarning()
    {
        var findings = Run(CleanRows().With(Row(4), Row(5), Filled(7, "FS-ISAC")));

        Set(findings).Should().Equal((ValidationCheck.Structure, Warning, "B7"));
        findings[0].CheckResult.Should().Be("Agreement row 7 follows empty table rows 4–6.");
        findings[0].QuestionText.Should().Be("name header");
    }

    [Fact]
    public void SeverityOverride_ChangesTheEvaluation()
    {
        var findings = Run(CleanRows().With(Row(4), Filled(6, "FS-ISAC")),
            overrides: new Dictionary<string, FindingEvaluation> { ["structure.agreement-row-gap"] = FindingEvaluation.Information });

        findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Information);
    }

    [Fact]
    public void RowOutsideTable_IsOneWarningPerRow()
    {
        var findings = IsaRowOutsideTableCheck.Emit(
            [new IsaRowOutsideTable(8, ["B8", "E8"])], 7, NoOverrides);

        findings.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Check = ValidationCheck.Structure,
            Evaluation = Warning,
            CellAddresses = "B8, E8",
            RequestedData = "N/A",
            CheckResult = "Row 8 is below the agreement table (last row 7) and holds content (B8, E8); it is not validated.",
        });
    }

    // ── cross-year.agreement-not-listed ──

    private static IReadOnlyList<ValidationFinding> NotListed(
        IReadOnlyList<IsaRow> current, IReadOnlyList<IsaRow> previous,
        IsaStructure? previousStructure = null, string requestedData = "N/A") =>
        IsaAgreementNotListedCheck.Emit(current, Structure(), previous, previousStructure ?? Structure(),
            NoOverrides, requestedData);

    [Fact]
    public void NotListed_AnActiveAgreementMissingThisYear_IsOneWarning()
    {
        var previous = new List<IsaRow> { Filled(4, "FS-ISAC"), Filled(5, "ENISA"), Row(6), Row(7) };

        var findings = NotListed(CleanRows(), previous);

        findings.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Check = Missing,
            Evaluation = Warning,
            CellAddresses = "B4:B7",
            QuestionNumber = (string?)null,
            QuestionText = "name header",
            RequestedData = "N/A",
            CheckResult = "Agreement 'ENISA' is listed in last year's response (B5) without a date of cessation, " +
                          "but is not listed in this year's table (B4:B7).",
        });
    }

    [Fact]
    public void NotListed_ACeasedAgreement_NeedNotBeListedAgain()
    {
        var previous = new List<IsaRow> { Filled(4, "FS-ISAC"), Filled(5, "ENISA", new DateTime(2024, 9, 1)), Row(6), Row(7) };

        NotListed(CleanRows(), previous).Should().BeEmpty();
    }

    [Fact]
    public void NotListed_AnAgreementListedAgainWithACessationDate_IsListed()
    {
        // FS-ISAC was active last year; this year it is listed with a cessation date.
        var current = CleanRows().With(Filled(4, "FS-ISAC", new DateTime(2025, 3, 31)));

        NotListed(current, [Filled(4, "FS-ISAC"), Row(5), Row(6), Row(7)]).Should().BeEmpty();
    }

    [Fact]
    public void NotListed_MatchesNamesTrimmedAndCaseInsensitive()
    {
        var current = CleanRows().With(Filled(4, "  fs-isac"));

        NotListed(current, [Filled(4, "FS-ISAC "), Row(5), Row(6), Row(7)]).Should().BeEmpty();
    }

    [Fact]
    public void NotListed_APlaceholderCessationDate_CountsAsNone()
    {
        var previous = new List<IsaRow>
        {
            Row(4, "ENISA", DateCell("C", 4, new DateTime(2023, 1, 4)), Cell("D", 4, "<date>"), "Scope"), Row(5), Row(6), Row(7),
        };

        Set(NotListed(CleanRows(), previous)).Should().Equal((Missing, Warning, "B4:B7"));
    }

    [Fact]
    public void NotListed_APreviousRowWithoutAName_IsNotChecked()
    {
        var previous = new List<IsaRow> { Row(4, validation: DateCell("C", 4, new DateTime(2023, 1, 4)), scope: "Scope"), Row(5), Row(6), Row(7) };

        NotListed(CleanRows(), previous).Should().BeEmpty();
    }

    [Fact]
    public void NotListed_ANameListedTwiceLastYear_IsReportedOnce_AtItsFirstRow()
    {
        var previous = new List<IsaRow> { Filled(4, "ENISA"), Filled(5, "enisa"), Row(6), Row(7) };

        var findings = NotListed(CleanRows(), previous);

        findings.Should().ContainSingle().Which.CheckResult.Should().Contain("(B4)");
    }

    [Fact]
    public void NotListed_AnUnusedCurrentRow_DoesNotCountAsListed()
    {
        // The current name cell is read only for used rows; a blank row never lists a name.
        NotListed(TemplateRows(), [Filled(4, "FS-ISAC"), Row(5), Row(6), Row(7)])
            .Select(f => f.CheckResult).Should().ContainSingle().Which.Should().Contain("'FS-ISAC'");
    }

    [Fact]
    public void NotListed_ReadsThePreviousResponseWithItsOwnColumns()
    {
        // Last year's layout: name in C, cessation in F (rows 10–11).
        var prvStructure = Structure(StructureJson(
            columns: TableColumns(name: "C", validation: "D", cessation: "F", scope: "G"), headerRow: 9, firstRow: 10, lastRow: 11));
        IsaRow Prev(int row, string name, string? ceased) => new()
        {
            RowNumber = row, Key = $"row-{row}", Text = "name header", IsUsed = true,
            Cells = new Dictionary<string, IsaCell>
            {
                ["C"] = Cell("C", row, name), ["D"] = Cell("D", row, "2023-01-01"), ["F"] = Cell("F", row, ceased),
                ["G"] = Cell("G", row, "Scope"),
            },
        };

        var findings = NotListed(CleanRows(), [Prev(10, "ENISA", null), Prev(11, "Europol", "2024-05-01")], prvStructure, "-");

        findings.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            CellAddresses = "B4:B7",
            RequestedData = "-",
            CheckResult = "Agreement 'ENISA' is listed in last year's response (C10) without a date of cessation, " +
                          "but is not listed in this year's table (B4:B7).",
        });
    }

    [Fact]
    public void NotListed_SeverityOverride_IsApplied()
    {
        var findings = IsaAgreementNotListedCheck.Emit(CleanRows(), Structure(),
            [Filled(4, "ENISA"), Row(5), Row(6), Row(7)], Structure(),
            new Dictionary<string, FindingEvaluation> { ["cross-year.agreement-not-listed"] = Error });

        findings.Should().ContainSingle().Which.Evaluation.Should().Be(Error);
    }
}
