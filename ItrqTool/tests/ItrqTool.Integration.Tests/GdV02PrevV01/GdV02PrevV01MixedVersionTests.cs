using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV01;
using Xunit;

namespace ItrqTool.Integration.Tests.GdV02PrevV01;

/// <summary>
/// Scenarios that only exist because the previous response is a v01 workbook: its identity keys live
/// in Q (not R), its header drift is gated alongside the v02 files, and a reworded v02 question still
/// matches its v01 predecessor by XrefId, so the cross-year deviation runs on the lifted v01 values.
/// (The comma-decimal native-value proof on the v01 previous side is the ported decimal deviation
/// trio in <see cref="GdV02PrevV01CrossYearPerturbationTests"/>.)
/// </summary>
public sealed class GdV02PrevV01MixedVersionTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv02prevv01-mixed", Guid.NewGuid().ToString("N"));

    private static void WithTrio(Action<string, string, string> body)
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            var previous = Path.Combine(dir, "previous.xlsx");
            GdV02PrevV01BaselineFactory.WriteCurrent(current);
            GdV02PrevV01BaselineFactory.WriteTemplate(template);
            GdV02PrevV01BaselineFactory.WritePrevious(previous);
            body(current, template, previous);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static void Edit(string path, Action<IXLWorksheet> edit)
    {
        using var wb = new XLWorkbook(path);
        edit(wb.Worksheet(GdV02PrevV01BaselineFactory.SheetName));
        wb.Save();
    }

    [Fact]
    public void MalformedKeyInV01Previous_HaltsWithOneFatalAddressedAtQ() => WithTrio((cur, tmp, prv) =>
    {
        Edit(prv, ws => ws.Cell(4, "Q").Value = "");   // v01 previous: xref column is Q

        var result = GdV02PrevV01PipelineRunner.Run(cur, tmp, prv);

        result.Halted.Should().BeTrue();
        GdV01Assert.Exactly(result.Findings,
            new GdV01ExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Fatal,
                "Q4", "Identity key in the previous response at row 4 is blank"));
    });

    [Fact]
    public void SectionHeaderDriftInV01PreviousOnly_HaltsWithOneFatalNamingThePrevious() => WithTrio((cur, tmp, prv) =>
    {
        Edit(prv, ws => ws.Cell(10, "D").Value = "G-ST (old)");

        var result = GdV02PrevV01PipelineRunner.Run(cur, tmp, prv);

        result.Halted.Should().BeTrue();
        GdV01Assert.Exactly(result.Findings,
            new GdV01ExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Fatal,
                "D10", "Section header in the previous response at D10 is 'G-ST (old)'"));
    });

    [Fact]
    public void RewordedQuestion_StillMatchedByXrefId_DeviationRunsOnLiftedV01Value() => WithTrio((cur, tmp, prv) =>
    {
        // The auditor reworded Q2 in v02 (current and template) and the response doubled A-01's answer
        // (v01 previous H11 = 2 → v02 current H11 = 4, +100 % ≥ 25 %). Matching is by XrefId only, so
        // the reworded question still pairs with its v01 predecessor and the deviation is reported.
        Edit(cur, ws => { ws.Cell(11, "D").Value = "Q2 text, reworded for v02"; ws.Cell(11, "H").Value = 4; });
        Edit(tmp, ws => ws.Cell(11, "D").Value = "Q2 text, reworded for v02");

        var result = GdV02PrevV01PipelineRunner.Run(cur, tmp, prv);

        GdV01Assert.Exactly(result.Findings,
            new GdV01ExpectedFinding(ValidationCheck.Deviation, FindingEvaluation.Information, "H11", ""));
    });
}
