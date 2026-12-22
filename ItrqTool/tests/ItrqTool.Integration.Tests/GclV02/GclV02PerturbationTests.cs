using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GclV01;
using static ItrqTool.Integration.Tests.GclV02.GclV02Fixture;

namespace ItrqTool.Integration.Tests.GclV02;

/// <summary>
/// Exact-set proof of GCL v02 validation through the real task, reader and structure gate, on workbooks
/// laid out by the production structure file (2025H2-2026H1 template). Each test perturbs the clean pair
/// and asserts the complete finding set. The last test runs the auditor's 2025H2-2026H1 template itself
/// (gitignored: it must be present in the checkout's <c>templates/</c> folder).
/// </summary>
public sealed class GclV02PerturbationTests
{
    private const ValidationCheck Missing = ValidationCheck.MissingResponse;
    private const ValidationCheck Sanity = ValidationCheck.SanityCheck;
    private const ValidationCheck Structure = ValidationCheck.Structure;
    private const FindingEvaluation Error = FindingEvaluation.Error;
    private const FindingEvaluation Fatal = FindingEvaluation.Fatal;

    private static GclExpectedFinding F(ValidationCheck check, string cell, string text, FindingEvaluation e = Error) =>
        new(check, e, cell, text);

    private static async Task<ValidationReport> Scenario(
        Action<IXLWorksheet>? editCurrent = null, Action<IXLWorksheet>? editTemplate = null,
        string? structureJson = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv02-perturbation", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            Write(current,  Kind.Current,  structureJson, editCurrent);
            Write(template, Kind.Template, structureJson, editTemplate);
            return await Run(dir, current, template, structureJson);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task CleanPair_WithOneIncidentForTwoAffectedEntities_HasNoFindings()
    {
        var report = await Scenario();

        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
        report.Sheet.Should().Be(Sheet);
    }

    [Fact]
    public async Task TemplatePlaceholdersLeft_AreMissingDataAtTheTotalsCells()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("C3").Value = "< Reference year >";
            ws.Cell("E7").Value = "< Total gross costs and losses > ";
            ws.Cell("F7").Value = "< Total recoveries > ";
        });

        GclAssert.Exactly(report.Findings,
            F(Missing, "C3", "Missing data: the placeholder '< Reference year >' was not replaced."),
            F(Missing, "E7", "Missing data: the placeholder '< Total gross costs and losses >' was not replaced."),
            F(Missing, "F7", "Missing data: the placeholder '< Total recoveries >' was not replaced."));
    }

    [Fact]
    public async Task BlankIdCellsInUsedRows_AreMissing()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            foreach (var cell in new[] { "E11", "H11", "I11", "D12" })
                ws.Cell(cell).Clear(XLClearOptions.Contents);
        });

        GclAssert.Exactly(report.Findings,
            F(Missing, "E11", "Missing data."), F(Missing, "H11", "Missing data."),
            F(Missing, "I11", "Missing data."), F(Missing, "D12", "Missing data."));
        report.Findings.Single(f => f.CellAddresses == "I11").QuestionText.Should()
            .StartWith("LEI code of the financial entity affected");
    }

    [Fact]
    public async Task OnlyANewColumnFilled_MarksTheRowUsed()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("H13").Value = Lei1);

        GclAssert.Exactly(report.Findings,
            F(Missing, "C13", "Missing data."), F(Missing, "D13", "Missing data."), F(Missing, "E13", "Missing data."),
            F(Missing, "F13", "Missing data."), F(Missing, "G13", "Missing data."), F(Missing, "I13", "Missing data."));
    }

    [Fact]
    public async Task SameIncidentForTheSameEntity_IsADuplicate()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("I11").Value = Lei1.ToLowerInvariant());

        GclAssert.Exactly(report.Findings,
            F(Sanity, "D11",
                $"Incident reference 'INC-2025-001' for affected entity '{Lei1.ToLowerInvariant()}' at D11 is already listed in row 10."));
    }

    [Fact]
    public async Task SameEntityForAnotherIncident_IsClean()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("I12").Value = Lei1);

        report.Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task MalformedLeis_AreWarnings_TheSubmittingEntityCodeIsNotFormatChecked()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("I10").Value = "TESTLEI0000000000136";
            ws.Cell("I12").Value = "TESTLEI00000000003";
            ws.Cell("H12").Value = "EUID DEHRB123456";
        });

        GclAssert.Exactly(report.Findings,
            F(Sanity, "I10", "LEI 'TESTLEI0000000000136' at I10 fails the check digits (ISO 17442, MOD 97-10).", FindingEvaluation.Warning),
            F(Sanity, "I12", "LEI 'TESTLEI00000000003' at I12 has 18 characters; an LEI has 20.", FindingEvaluation.Warning));
    }

    [Fact]
    public async Task TotalsNotMatchingTheRows_AreSumMismatches_AgainstTheMovedColumns()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("E7").Value = 160.7;
            ws.Cell("F7").Value = 25.004;
        });

        GclAssert.Exactly(report.Findings,
            F(Sanity, "E7", "Total at E7 (160.7) does not equal the sum of the incident rows F10:F1090 (160.75)."));
    }

    [Fact]
    public async Task TotalsEnteredAboveTheirColumns_AreNotWhereTheTemplatePutsThem()
    {
        // F7/G7 instead of the template's E7/F7: E7 is missing, F7 is read as the total recoveries and
        // G7 is not read.
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("E7").Clear(XLClearOptions.Contents);
            ws.Cell("F7").Value = GrossTotal;
            ws.Cell("G7").Value = RecoveriesTotal;
        });

        GclAssert.Exactly(report.Findings,
            F(Missing, "E7", "Missing data."),
            F(Sanity, "F7", "Total at F7 (160.75) does not equal the sum of the incident rows G10:G1090 (25)."));
    }

    [Fact]
    public async Task TotalsCellsMovedInTheStructureFile_AreReadAndCheckedThere()
    {
        var moved = EditedStructureJson(root =>
        {
            var totals = root["totals"]!.AsObject();
            totals["grossCostsCell"] = "F7";
            totals["recoveriesCell"] = "G7";
        });

        var clean = await Scenario(structureJson: moved);
        var mismatch = await Scenario(structureJson: moved, editCurrent: ws => ws.Cell("G7").Value = 26);

        clean.Findings.Should().BeEmpty();
        GclAssert.Exactly(mismatch.Findings,
            F(Sanity, "G7", "Total at G7 (26) does not equal the sum of the incident rows G10:G1090 (25)."));
    }

    [Fact]
    public async Task ReferencePeriod_AcceptsTheTemplatesSpelling_AndRejectsTheCorrectOne()
    {
        // The template's enforced list still spells August–July "Auf-Jul" (template defect, for the auditor).
        var accepted = await Scenario(editCurrent: ws => ws.Cell("C5").Value = "Auf-Jul");
        var rejected = await Scenario(editCurrent: ws => ws.Cell("C5").Value = "Aug-Jul");

        accepted.Findings.Should().BeEmpty();
        GclAssert.Exactly(rejected.Findings,
            F(ValidationCheck.InputConformance, "C5", "Value 'Aug-Jul' at C5 is not allowed"));
    }

    [Fact]
    public async Task TheV01ReferencePeriodLabel_HaltsWithTheLabelFinding()
    {
        var report = await Scenario(editCurrent: ws =>
            ws.Cell("B5").Value = "Reference period (e.g Jan-Dec meaning 01/01-31/12)");

        report.Halted.Should().BeTrue();
        GclAssert.Exactly(report.Findings,
            F(Structure, "B5", "Label in the current response at B5 does not match", Fatal));
    }

    [Fact]
    public async Task AV01Workbook_FailsTheHeaderGate_AndHaltsOnTheLabel()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv02-v01wb", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            GclV01Fixture.Write(current, GclV01Fixture.Kind.Current);
            Write(template, Kind.Template);

            var report = await Run(dir, current, template);

            report.Halted.Should().BeTrue();
            report.Findings.Select(f => (f.Check, f.Evaluation, f.CellAddresses)).Should().Equal(
                (Structure, Fatal, "D9, E9, F9, G9, H9, I9"),
                (Structure, Fatal, "B5"));
            report.Findings[0].CheckResult.Should().Contain("structure.unexpected-worksheet-structure");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task RowBelowTheTable_IsAWarning()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("D1091").Value = "INC-2025-999";
            ws.Cell("I1091").Value = Lei1;
        });

        GclAssert.Exactly(report.Findings,
            F(Structure, "D1091, I1091", "Row 1091 is below the incident table (last row 1090)", FindingEvaluation.Warning));
    }

    [Fact]
    public async Task EmptyTable_WithZeroTotals_IsClean()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Range("C10:I12").Clear(XLClearOptions.Contents);
            ws.Cell("E7").Value = 0;
            ws.Cell("F7").Value = 0;
        });

        report.Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task The2025H2Template_PassesTheGates_AndOnlyItsPlaceholdersAreReported()
    {
        // The auditor's template, used as the response and as the template: the real headers and labels
        // pass both gates, the two DVs on C5 are no problem, and only the placeholders are left — the
        // totals ones at E7/F7, where the template keeps them.
        var template = Path.Combine(SolutionRoot(), "templates", "ITRQ_RefYear2025H2-2026H1_CustomFormat_Template.xlsx");
        File.Exists(template).Should().BeTrue($"the auditor template must be present (gitignored): {template}");
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv02-template", Guid.NewGuid().ToString("N"));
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
