using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using static ItrqTool.Integration.Tests.IsaV01.IsaV01Fixture;

namespace ItrqTool.Integration.Tests.IsaV01;

/// <summary>
/// Exact-set proof of ISA v01 validation through the real task, reader and structure gate, on workbooks
/// laid out by the production structure file (v01 layout). Each test perturbs the clean trio and
/// asserts the complete finding set. The last test runs a real auditor template in this layout itself
/// (gitignored: it must be present in the checkout's <c>templates/</c> folder).
/// </summary>
public sealed class IsaV01PerturbationTests
{
    private const ValidationCheck Missing = ValidationCheck.MissingResponse;
    private const ValidationCheck Sanity = ValidationCheck.SanityCheck;
    private const ValidationCheck Structure = ValidationCheck.Structure;
    private const FindingEvaluation Error = FindingEvaluation.Error;
    private const FindingEvaluation Warning = FindingEvaluation.Warning;
    private const string NameColumn = "B4:B535";

    private static IsaExpectedFinding F(ValidationCheck check, string cell, string text, FindingEvaluation e = Error) =>
        new(check, e, cell, text);

    /// <summary>Last year's layout one row lower: header row 4, agreements from row 5 (to row 300).</summary>
    private static string ShiftedStructureJson() => EditedStructureJson(root =>
    {
        var table = root["table"]!.AsObject();
        table["headerRow"] = 4;
        table["firstRow"] = 5;
        table["lastRow"] = 300;
    });

    private static async Task<ValidationReport> Scenario(
        Action<IXLWorksheet>? editCurrent = null, Action<IXLWorksheet>? editTemplate = null,
        Action<IXLWorksheet>? editPrevious = null,
        string? previousWorkbookStructureJson = null, string? previousStructureJson = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-isav01-perturbation", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            var previous = Path.Combine(dir, "previous.xlsx");
            Write(current,  Kind.Current,  edit: editCurrent);
            Write(template, Kind.Template, edit: editTemplate);
            Write(previous, Kind.Previous, previousWorkbookStructureJson, editPrevious);
            return await Run(dir, current, template, previous, previousStructureJson: previousStructureJson);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task CleanTrio_HasNoFindings()
    {
        var report = await Scenario();

        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
        report.Sheet.Should().Be(Sheet);
    }

    [Fact]
    public async Task BlankRequiredCells_AreMissing_AndTheAgreementNoLongerCountsAsListed()
    {
        // Row 5 keeps only its cessation date: name, validation date and scope are missing, and last
        // year's still-active CERT-EU is no longer listed by name.
        var report = await Scenario(editCurrent: ws =>
        {
            foreach (var cell in new[] { "B5", "C5", "E5" })
                ws.Cell(cell).Clear(XLClearOptions.Contents);
        });

        IsaAssert.Exactly(report.Findings,
            F(Missing, "B5", "Missing data."), F(Missing, "C5", "Missing data."), F(Missing, "E5", "Missing data."),
            F(Missing, NameColumn, "Agreement 'CERT-EU' is listed in last year's response (B5)", Warning));
    }

    [Fact]
    public async Task TextDate_IsNotConformant()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("C4").Value = "early 2019");

        IsaAssert.Exactly(report.Findings,
            F(ValidationCheck.InputConformance, "C4", "Value 'early 2019' at C4 is not allowed by the data-validation rule"));
    }

    [Fact]
    public async Task ChangedDateDv_OnAnUnusedRow_IsRuleChanged()
    {
        var report = await Scenario(editCurrent: ws =>
            ws.Cell("D400").CreateDataValidation().Date.GreaterThan(DateTime.FromOADate(2)));

        IsaAssert.Exactly(report.Findings,
            F(ValidationCheck.FrozenConstraint, "D400", "Data-validation rule at D400 differs from the template."));
    }

    [Fact]
    public async Task CessationBeforeValidation_IsASanityError()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("D5").Value = new DateTime(2020, 1, 1));

        IsaAssert.Exactly(report.Findings,
            F(Sanity, "D5", "The date of cessation at D5 (2020-01-01) is earlier than the date of validation at C5 (2021-06-15)."));
    }

    [Fact]
    public async Task DuplicateName_IsReported()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("B6").Value = " cert-eu");

        IsaAssert.Exactly(report.Findings,
            F(Sanity, "B6", "Agreement name 'cert-eu' at B6 is already used at B5."));
    }

    [Fact]
    public async Task AgreementAfterEmptyRows_IsAGapWarning()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Range("B6:E6").CopyTo(ws.Cell("B9"));
            ws.Range("B6:E6").Clear(XLClearOptions.Contents);
        });

        IsaAssert.Exactly(report.Findings,
            F(Structure, "B9", "Agreement row 9 follows empty table rows 6–8.", Warning));
    }

    [Fact]
    public async Task RowBelowTheTable_IsAWarning_EvenWhereTheTemplateDvStillApplies()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("B536").Value = "Europol EC3";
            ws.Cell("C536").Value = new DateTime(2025, 1, 1);
        });

        IsaAssert.Exactly(report.Findings,
            F(Structure, "B536, C536", "Row 536 is below the agreement table (last row 535)", Warning));
    }

    [Fact]
    public async Task AnAgreementStillActiveLastYear_MissingThisYear_IsAWarning()
    {
        // Europol EC3 has no cessation date last year, and is not listed this year.
        var report = await Scenario(editPrevious: ws => ws.Cell("D6").Clear(XLClearOptions.Contents));

        IsaAssert.Exactly(report.Findings,
            F(Missing, NameColumn,
                "Agreement 'Europol EC3' is listed in last year's response (B6) without a date of cessation, " +
                "but is not listed in this year's table (B4:B535).", Warning));
    }

    [Fact]
    public async Task ANameWrittenDifferently_InCaseAndSpaces_IsStillListed()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("B4").Value = "  fs-isac ");

        report.Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyTable_IsClean_ButLastYearsActiveAgreementsAreNotListed()
    {
        var report = await Scenario(editCurrent: ws => ws.Range("B4:E6").Clear(XLClearOptions.Contents));

        IsaAssert.Exactly(report.Findings,
            F(Missing, NameColumn, "'FS-ISAC'", Warning),
            F(Missing, NameColumn, "'CERT-EU'", Warning));
    }

    [Fact]
    public async Task ChangedTableHeader_IsAStructureFatal_AndTheChecksStillRun()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("E3").Value = "Scope";
            ws.Cell("E6").Clear(XLClearOptions.Contents);
        });

        report.Halted.Should().BeNull();
        IsaAssert.Exactly(report.Findings,
            F(Structure, "E3", "structure.unexpected-worksheet-structure", FindingEvaluation.Fatal),
            F(Missing, "E6", "Missing data."));
    }

    [Fact]
    public async Task PreviousWithItsOwnShiftedStructure_IsReadAtItsOwnRows()
    {
        var shifted = ShiftedStructureJson();

        var clean = await Scenario(previousWorkbookStructureJson: shifted, previousStructureJson: shifted);
        var active = await Scenario(editPrevious: ws => ws.Cell("D7").Clear(XLClearOptions.Contents),
            previousWorkbookStructureJson: shifted, previousStructureJson: shifted);

        clean.Findings.Should().BeEmpty();
        IsaAssert.Exactly(active.Findings,
            F(Missing, NameColumn, "Agreement 'Europol EC3' is listed in last year's response (B7)", Warning));
    }

    [Fact]
    public async Task PreviousWithAShiftedLayout_ReadWithThisYearsStructure_FailsItsGate()
    {
        // Control for the test above: the same shifted workbook against the production file. The header row
        // does not match (gate Fatal, the run continues); row 4 then holds last year's headers, whose
        // "cessation" cell is filled, so no agreement is taken for a still-active one that is missing.
        var report = await Scenario(previousWorkbookStructureJson: ShiftedStructureJson());

        report.Halted.Should().BeNull();
        IsaAssert.Exactly(report.Findings,
            F(Structure, "B3, C3, D3, E3", "'previous.xlsx' does not match the expected isa-v01 structure", FindingEvaluation.Fatal));
    }

    [Fact]
    public async Task SeverityOverride_IsApplied()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-isav01-override", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (current, template, previous) =
                (Path.Combine(dir, "c.xlsx"), Path.Combine(dir, "t.xlsx"), Path.Combine(dir, "p.xlsx"));
            Write(current, Kind.Current);
            Write(template, Kind.Template);
            Write(previous, Kind.Previous, edit: ws => ws.Cell("D6").Clear(XLClearOptions.Contents));

            var report = await Run(dir, current, template, previous,
                extraParameters: new() { ["severityOverrides"] = "cross-year.agreement-not-listed=Error" });

            report.Findings.Should().ContainSingle().Which.Evaluation.Should().Be(Error);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task TheAuditorTemplate_PassesTheGate_AndIsClean()
    {
        // The auditor template as the response, the template and last year's response: the real
        // title and headers pass the gate, its Date DV (C4:D1000) is the rule every row is checked against,
        // and the empty table gives no findings.
        var template = Path.Combine(SolutionRoot(), "templates", "ITRQ_RefYear2025_CustomFormat_Template.xlsx");
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-isav01-template", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var report = await Run(dir, template, template, template);

            report.Halted.Should().BeNull();
            report.Findings.Should().BeEmpty();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}
