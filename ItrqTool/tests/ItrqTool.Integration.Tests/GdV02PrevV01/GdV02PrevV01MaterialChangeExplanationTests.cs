using System.IO;
using ClosedXML.Excel;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV01;
using Xunit;

namespace ItrqTool.Integration.Tests.GdV02PrevV01;

/// <summary>
/// The two GD v02 column-M rules on real workbooks, as exact sets:
/// Rule 1 — M (how-explanation) is required on an answer whose L (material change) is a configured
/// trigger; Rule 2 — every configured trigger must be in L's template data-validation list.
/// Baseline: Q2:A-01 (row 11) has L = "Yes" and M filled; Q2:A-02 (row 12) has L = "No".
/// </summary>
public sealed class GdV02PrevV01MaterialChangeExplanationTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv02prevv01-m", Guid.NewGuid().ToString("N"));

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
    public void Rule1_LYesAndMBlank_ExactlyOneErrorAtM11() => WithTrio((cur, tmp, prv) =>
    {
        Edit(cur, ws => ws.Cell(11, "M").Value = "");

        var result = GdV02PrevV01PipelineRunner.Run(cur, tmp, prv);

        GdV01Assert.Exactly(result.Findings,
            new GdV01ExpectedFinding(ValidationCheck.ConditionalRequirement, FindingEvaluation.Error,
                "M11", "M11 is required because L11 is 'Yes', but it is blank."));
    });

    [Fact]
    public void Rule1_SecondAnswerSwitchedToYes_OnlyThatAnswerFires() => WithTrio((cur, tmp, prv) =>
    {
        // A-02 (row 12) now reports a material change but explains nothing; A-01 stays explained.
        Edit(cur, ws => ws.Cell(12, "L").Value = "Yes");

        var result = GdV02PrevV01PipelineRunner.Run(cur, tmp, prv);

        GdV01Assert.Exactly(result.Findings,
            new GdV01ExpectedFinding(ValidationCheck.ConditionalRequirement, FindingEvaluation.Error,
                "M12", "L12 is 'Yes'"));
    });

    [Fact]
    public void Rule1_LNoAndMBlank_NoFinding() => WithTrio((cur, tmp, prv) =>
    {
        Edit(cur, ws => { ws.Cell(11, "L").Value = "No"; ws.Cell(11, "M").Value = ""; });

        GdV01Assert.Exactly(GdV02PrevV01PipelineRunner.Run(cur, tmp, prv).Findings);
    });

    [Fact]
    public void Rule2_ConfiguredTriggerNotInTemplateList_ExactlyOneFatalAtL() => WithTrio((cur, tmp, prv) =>
    {
        var config = GdV02PrevV01BaselineFactory.Config(["Changed"]);   // the L list is "Yes,No"

        var result = GdV02PrevV01PipelineRunner.Run(
            config, GdV02PrevV01BaselineFactory.PreviousConfig(), cur, tmp, prv);

        GdV01Assert.Exactly(result.Findings,
            new GdV01ExpectedFinding(ValidationCheck.ConfigConsistency, FindingEvaluation.Fatal,
                "L", "Configured trigger value 'Changed' is not a member"));
    });

    [Fact]
    public void Rule2_TemplateLListMissing_FatalPlusFrozenConstraintOnBothLCells() => WithTrio((cur, tmp, prv) =>
    {
        // The template's L dropdowns are removed: the trigger cannot be verified (Rule 2), and the
        // current response's L rule no longer matches the template's (frozen constraint, per answer).
        Edit(tmp, ws => ws.DataValidations.Delete(dv => dv.Ranges.Any(r => r.RangeAddress.FirstAddress.ColumnLetter == "L")));

        var result = GdV02PrevV01PipelineRunner.Run(cur, tmp, prv);

        GdV01Assert.Exactly(result.Findings,
            new GdV01ExpectedFinding(ValidationCheck.ConfigConsistency, FindingEvaluation.Fatal,
                "L", "could not be resolved"),
            new GdV01ExpectedFinding(ValidationCheck.FrozenConstraint, FindingEvaluation.Error,
                "L11", ""),
            new GdV01ExpectedFinding(ValidationCheck.FrozenConstraint, FindingEvaluation.Error,
                "L12", ""));
    });
}
