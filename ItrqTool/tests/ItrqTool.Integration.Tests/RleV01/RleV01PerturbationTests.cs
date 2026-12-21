using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using static ItrqTool.Integration.Tests.RleV01.RleV01Fixture;

namespace ItrqTool.Integration.Tests.RleV01;

/// <summary>
/// Exact-set proof of RLE v01 validation through the real task, reader and structure gate, on workbooks
/// laid out by the production structure file (2025 template: domains D3/D5/D7/D9, answers on 4/6/8/10).
/// Each test perturbs the clean trio and asserts the complete finding set.
/// </summary>
public sealed class RleV01PerturbationTests
{
    private static async Task<ValidationReport> Scenario(
        Action<IXLWorksheet>? editCurrent = null,
        Action<IXLWorksheet>? editTemplate = null,
        Action<IXLWorksheet>? editPrevious = null,
        string? previousStructureJson = null,
        string? previousWorkbookStructureJson = null,
        string? currentStructureJson = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-rlev01-perturbation", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            var previous = Path.Combine(dir, "previous.xlsx");
            Write(current,  Kind.Current,  edit: editCurrent);
            Write(template, Kind.Template, edit: editTemplate);
            Write(previous, Kind.Previous, previousWorkbookStructureJson ?? previousStructureJson, editPrevious);
            return await Run(dir, current, template, previous, currentStructureJson, previousStructureJson);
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
    public async Task BlankAnswerAndBlankExplanation_AreMissingResponses()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("G6").Clear(XLClearOptions.Contents);
            ws.Cell("H8").Clear(XLClearOptions.Contents);
        });

        RleAssert.Exactly(report.Findings,
            new RleExpectedFinding(ValidationCheck.MissingResponse, FindingEvaluation.Error, "G6",
                "IT availability and continuity risk: Missing data (risk level)."),
            new RleExpectedFinding(ValidationCheck.MissingResponse, FindingEvaluation.Error, "H8",
                "IT change risk: Missing data (explanation)."));
    }

    [Fact]
    public async Task AnswerOutsideTheList_IsNotConformant_AndAChange()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("G4").Value = 5);

        RleAssert.Exactly(report.Findings,
            new RleExpectedFinding(ValidationCheck.InputConformance, FindingEvaluation.Error, "G4",
                "IT security risk: Value '5' at G4 is not allowed by the data-validation rule: List: 1 | 2 | 3 | 4."),
            new RleExpectedFinding(ValidationCheck.Deviation, FindingEvaluation.Information, "G4",
                "IT security risk: Answer at G4 changed from 2 (previous year) to 5."));
    }

    [Fact]
    public async Task AnswerDvChangedInTheResponse_IsAFrozenConstraintFinding()
    {
        var report = await Scenario(editCurrent: ws =>
        {
            ws.Cell("G10").GetDataValidation().Clear();
            ws.Cell("G10").CreateDataValidation().List("\"1,2,3\"");
        });

        RleAssert.Exactly(report.Findings,
            new RleExpectedFinding(ValidationCheck.FrozenConstraint, FindingEvaluation.Error, "G10",
                "IT data integrity risk: Data-validation rule at G10 differs from the template. " +
                "Expected (template): List: 1 | 2 | 3 | 4. Actual (response): List: 1 | 2 | 3."));
    }

    [Fact]
    public async Task ChangedRiskLevel_IsInformation()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("G8").Value = 3);

        RleAssert.Exactly(report.Findings,
            new RleExpectedFinding(ValidationCheck.Deviation, FindingEvaluation.Information, "G8",
                "IT change risk: Answer at G8 changed from 2 (previous year) to 3."));
    }

    [Fact]
    public async Task WrongDomainName_HaltsWithOneFatalFinding()
    {
        var report = await Scenario(editCurrent: ws => ws.Cell("D5").Value = "IT availability risk");

        report.Halted.Should().BeTrue();
        RleAssert.Exactly(report.Findings,
            new RleExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Fatal, "D5",
                "Domain name in the current response at D5 does not match; its answers cannot be attributed to the domain." +
                "\nExpected: IT\u00B7availability\u00B7and\u00B7continuity\u00B7risk" +
                "\nActual: IT\u00B7availability\u00B7risk"));
    }

    [Fact]
    public async Task ChangedRow2Header_FailsTheStructureGate()
    {
        var report = await Scenario(editTemplate: ws => ws.Cell("G2").Value = "Risk level");

        RleAssert.Exactly(report.Findings,
            new RleExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Fatal, "G2",
                "structure.unexpected-worksheet-structure"));
    }

    // The previous year's template: reference period 2024 in D2, one row lower, no data-integrity domain.
    private static string Previous2024StructureJson() => EditedStructureJson(root =>
    {
        var domain = root["columns"]!["domain"]!.AsObject();
        domain["header"] = domain["header"]!.GetValue<string>().Replace("2025", "2024");
        root["domains"] = JsonNode.Parse("""
            [ { "row": 4, "name": "IT security risk" },
              { "row": 6, "name": "IT availability and continuity risk" },
              { "row": 8, "name": "IT change risk" } ]
            """);
    });

    [Fact]
    public async Task PreviousWithItsOwnStructure_IsComparedWhereItHasTheDomain()
    {
        // Current: security 2 → 4 (changed) and data integrity 1 → 3 (no previous counterpart).
        var report = await Scenario(
            editCurrent: ws => { ws.Cell("G4").Value = 4; ws.Cell("G10").Value = 3; },
            previousStructureJson: Previous2024StructureJson());

        RleAssert.Exactly(report.Findings,
            new RleExpectedFinding(ValidationCheck.Deviation, FindingEvaluation.Information, "G4",
                "IT security risk: Answer at G4 changed from 2 (previous year) to 4."));
    }

    // Control: the same 2024 previous workbook checked against the 2025 structure file. Its row-2 header
    // and its domain rows do not match, so the gate and the domain-name gate both report it — the run
    // halts instead of silently comparing the wrong rows.
    [Fact]
    public async Task PreviousWithAnotherLayout_ReadWithTheCurrentStructure_IsReportedAndHalts()
    {
        var report = await Scenario(previousWorkbookStructureJson: Previous2024StructureJson());

        report.Halted.Should().BeTrue();
        report.Findings.Should().Contain(f =>
            f.CellAddresses.Contains("D2") && f.CheckResult.StartsWith("structure.unexpected-worksheet-structure"));
        report.Findings.Where(f => f.CheckResult.StartsWith("Domain name in the previous response"))
            .Select(f => f.CellAddresses).Should().Equal("D3", "D5", "D7", "D9");
        report.Findings.Should().OnlyContain(f => f.Evaluation == FindingEvaluation.Fatal);
    }
}
