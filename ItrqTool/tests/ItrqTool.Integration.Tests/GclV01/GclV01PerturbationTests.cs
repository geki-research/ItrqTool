using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using static ItrqTool.Integration.Tests.GclV01.GclV01Fixture;

namespace ItrqTool.Integration.Tests.GclV01;

/// <summary>
/// Exact-set proof of GCL v01 validation through the real task, reader and structure gate, on workbooks
/// laid out by the production structure file (v01 layout). Each test perturbs the clean pair and
/// asserts the complete finding set. The last test runs a real auditor template in this layout itself
/// (gitignored: it must be present in the checkout's <c>templates/</c> folder).
/// </summary>
public sealed class GclV01PerturbationTests
{
    private const ValidationCheck Missing = ValidationCheck.MissingResponse;
    private const ValidationCheck Sanity = ValidationCheck.SanityCheck;
    private const ValidationCheck Structure = ValidationCheck.Structure;
    private const FindingEvaluation Error = FindingEvaluation.Error;

    private static GclExpectedFinding F(ValidationCheck check, string cell, string text, FindingEvaluation e = Error) =>
        new(check, e, cell, text);

    private static async Task<ValidationReport> Scenario(
        Action<IXLWorksheet>? editCurrent = null, Action<IXLWorksheet>? editTemplate = null,
        string? workbookStructureJson = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv01-perturbation", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            Write(current,  Kind.Current,  workbookStructureJson, editCurrent);
            Write(template, Kind.Template, edit: editTemplate);
            return await Run(dir, current, template);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task CleanPair_HasNoFindings()
    {
        var report = await Scenario();

        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
        report.Sheet.Should().Be(Sheet);
    }

    [Fact]
    public async Task TemplatePlaceholdersLeft_AreMissingData()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("C3").Value = "< Reference year >";
            ws.Cell("C5").Value = "< Reference period >";
            ws.Cell("F7").Value = "< Total recoveries > ";
        });

        GclAssert.Exactly(report.Findings,
            F(Missing, "C3", "Missing data: the placeholder '< Reference year >' was not replaced."),
            F(Missing, "C5", "Missing data: the placeholder '< Reference period >' was not replaced."),
            F(Missing, "F7", "Missing data: the placeholder '< Total recoveries >' was not replaced."));
    }

    [Fact]
    public async Task OwnPlaceholders_AreMissingData_AndTheSumIsSkipped()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("C3").Value = "<tbd>";
            ws.Cell("E11").Value = "n/a>";
        });

        GclAssert.Exactly(report.Findings,
            F(Missing, "C3", "the placeholder '<tbd>'"),
            F(Missing, "E11", "the placeholder 'n/a>'"));
    }

    [Fact]
    public async Task BlankCellsInAUsedRow_AreMissing()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            foreach (var cell in new[] { "C12", "D12", "F12" })
                ws.Cell(cell).Clear(XLClearOptions.Contents);
            ws.Cell("F7").Value = 20;
        });

        GclAssert.Exactly(report.Findings,
            F(Missing, "C12", "Missing data."), F(Missing, "D12", "Missing data."), F(Missing, "F12", "Missing data."));
    }

    [Fact]
    public async Task NonNumericAndNegativeAmounts_AreReported()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("E10").Value = "120,5";
            ws.Cell("F11").Value = -5;
            ws.Cell("F7").Value = 20;
        });

        GclAssert.Exactly(report.Findings,
            F(Sanity, "E10", "Value '120,5' at E10 is not a number."),
            F(Sanity, "F11", "Value -5 at F11 is below 0."));
    }

    [Fact]
    public async Task ZeroAmounts_AreClean()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("E12").Value = 0;
            ws.Cell("F12").Value = 0;
            ws.Cell("E7").Value = 150.75;
            ws.Cell("F7").Value = 20;
        });

        report.Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task TotalsNotMatchingTheRows_AreSumMismatches()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("E7").Value = 160.7;
            ws.Cell("F7").Value = 25.004;
        });

        GclAssert.Exactly(report.Findings,
            F(Sanity, "E7", "Total at E7 (160.7) does not equal the sum of the incident rows E10:E1090 (160.75)."));
    }

    [Fact]
    public async Task DuplicateReference_IsReported()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("D12").Value = "inc-2025-001");

        GclAssert.Exactly(report.Findings,
            F(Sanity, "D12", "Incident reference 'inc-2025-001' at D12 is already used at D10."));
    }

    [Fact]
    public async Task IncidentAfterEmptyRows_IsAGapWarning()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Range("C12:F12").CopyTo(ws.Cell("C15"));
            ws.Range("C12:F12").Clear(XLClearOptions.Contents);
        });

        GclAssert.Exactly(report.Findings,
            F(Structure, "B15", "Incident row 15 follows empty table rows 12–14.", FindingEvaluation.Warning));
    }

    [Fact]
    public async Task RenumberedIncident_IsAFrozenValueError()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("B20").Value = 99);

        GclAssert.Exactly(report.Findings,
            F(ValidationCheck.FrozenValue, "B20", "Expected (template): 11. Actual (response): 99."));
    }

    [Fact]
    public async Task ChangedDateDv_AndATextDate_AreReported()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("C500").CreateDataValidation().Date.GreaterThan(DateTime.FromOADate(2));
            ws.Cell("C11").Value = "soon";
        });

        GclAssert.Exactly(report.Findings,
            F(ValidationCheck.FrozenConstraint, "C500", "Data-validation rule at C500 differs from the template."),
            F(ValidationCheck.InputConformance, "C11", "Value 'soon' at C11 is not allowed by the data-validation rule"));
    }

    [Fact]
    public async Task YearTypeOutsideTheList_IsNotConformant()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("C4").Value = "Fiscal year");

        GclAssert.Exactly(report.Findings,
            F(ValidationCheck.InputConformance, "C4",
                "Value 'Fiscal year' at C4 is not allowed by the data-validation rule: List: Calendar year | Accounting year."));
    }

    [Fact]
    public async Task ReferencePeriod_AcceptsTheTemplatesSpelling_AndRejectsTheCorrectOne()
    {
        // The auditor template's enforced list spells August–July "Auf-Jul" (template defect, for the auditor).
        var accepted = await Scenario(editCurrent: ws => ws.Cell("C5").Value = "Auf-Jul");
        var rejected = await Scenario(editCurrent: ws => ws.Cell("C5").Value = "Aug-Jul");

        accepted.Findings.Should().BeEmpty();
        GclAssert.Exactly(rejected.Findings,
            F(ValidationCheck.InputConformance, "C5", "Value 'Aug-Jul' at C5 is not allowed"));
    }

    [Fact]
    public async Task RowBelowTheTable_IsAWarning()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("D1091").Value = "INC-2025-999";
            ws.Cell("E1091").Value = 4;
        });

        GclAssert.Exactly(report.Findings,
            F(Structure, "D1091, E1091", "Row 1091 is below the incident table (last row 1090)", FindingEvaluation.Warning));
    }

    [Fact]
    public async Task ChangedFieldLabel_HaltsWithTheLabelFinding()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("B4").Value = "Calendar vs Accounting year";
            ws.Cell("E7").Value = 1;
        });

        report.Halted.Should().BeTrue();
        GclAssert.Exactly(report.Findings,
            F(Structure, "B4", "Label in the current response at B4 does not match", FindingEvaluation.Fatal));
    }

    [Fact]
    public async Task ChangedTableHeader_IsAStructureFatal_AndTheChecksStillRun()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("E9").Value = "Gross costs";
            ws.Cell("E7").Value = 1;
        });

        report.Halted.Should().BeNull();
        GclAssert.Exactly(report.Findings,
            F(Structure, "E9", "structure.unexpected-worksheet-structure", FindingEvaluation.Fatal),
            F(Sanity, "E7", "Total at E7 (1)"));
    }

    [Fact]
    public async Task EmptyTable_WithZeroTotals_IsClean()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Range("C10:F12").Clear(XLClearOptions.Contents);
            ws.Cell("E7").Value = 0;
            ws.Cell("F7").Value = 0;
        });

        report.Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task TheAuditorTemplate_PassesTheGates_AndOnlyItsPlaceholdersAreReported()
    {
        // The auditor template, used as the response and as the template: the real headers and
        // labels pass both gates, the two DVs on C5 are no problem, and only the placeholders are left.
        var template = Path.Combine(SolutionRoot(), "templates", "ITRQ_RefYear2025_CustomFormat_Template.xlsx");
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv01-template", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var report = await Run(dir, template, template);

            report.Halted.Should().BeNull();
            GclAssert.Exactly(report.Findings,
                F(Missing, "C3", "'< Reference year >'"),
                F(Missing, "C4", "'< Accounting year/Calendar year >'"),
                F(Missing, "C5", "'< Reference period >'"),
                F(Missing, "E7", "'< Total gross costs and losses >'"),
                F(Missing, "F7", "'< Total recoveries >'"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}
