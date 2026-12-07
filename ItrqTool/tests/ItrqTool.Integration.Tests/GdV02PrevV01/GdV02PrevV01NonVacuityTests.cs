using System.IO;
using FluentAssertions;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;
using ItrqTool.Tasks.GeneralDataValidationV02;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ItrqTool.Integration.Tests.GdV02PrevV01;

/// <summary>
/// Foundational GD v02 (previous v01) tests: the derived v02 current workbook parses sanely with the
/// v02 parser (provided-by from P, xref from R, M filled where L = Yes), and the clean mixed-version
/// trio (v02 current + v02 template + v01 previous) yields zero findings.
/// </summary>
public sealed class GdV02PrevV01NonVacuityTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv02prevv01-nonvacuity", Guid.NewGuid().ToString("N"));

    [Fact]
    public void DerivedV02Current_ParsesSanely_WithShiftedColumnsAndM()
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "gd_current.xlsx");
            GdV02PrevV01BaselineFactory.WriteCurrent(path);

            var config = GdV02PrevV01BaselineFactory.Config();
            var reader = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
            var result = GdV02QuestionParser.Parse(
                reader.ReadRows(path, config.SheetName),
                GdV02Profile.Build(config, "Q").Layout, config, new List<TaskMessage>());

            result.Malformed.Should().BeEmpty("the R column carries the shifted v01 Q xrefs");
            result.Questions.Select(q => q.XrefId).Should().Equal("Q1", "Q2");

            var q1 = result.Questions[0].Answers.Should().ContainSingle().Subject;
            q1.AnchorRow.Should().Be(4);
            q1.Answer.Should().Be("1");
            q1.MaterialChange.Should().BeNull("Q1 sits in G-CO, where L is not used");
            q1.HowExplanation.Should().BeNull("M is filled only where L = Yes");
            q1.Explanations.Should().ContainSingle().Which.Current.Should().Be("cur1");

            var q2 = result.Questions[1];
            q2.SectionName.Should().Be("G-ST");
            q2.Answers.Select(a => a.AnswerId).Should().Equal("A-01", "A-02");
            q2.Answers.Select(a => a.AnchorRow).Should().Equal(11, 12);
            q2.Answers.Select(a => a.Answer).Should().Equal("2", "3");
            q2.Answers[0].MaterialChange.Should().Be("Yes");
            q2.Answers[0].HowExplanation.Should().Be("how changed (row 11)", "M is filled where L = Yes");
            q2.Answers[0].ProvidedBy.Should().Be("TestOU", "provided-by is read from P");
            q2.Answers[1].MaterialChange.Should().Be("No");
            q2.Answers[1].HowExplanation.Should().BeNull("M stays blank where L = No");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void Pipeline_CleanMixedVersionTrio_ZeroFindings()
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var currentPath  = Path.Combine(dir, "gd_current.xlsx");
            var templatePath = Path.Combine(dir, "gd_template.xlsx");
            var previousPath = Path.Combine(dir, "gd_previous.xlsx");
            GdV02PrevV01BaselineFactory.WriteCurrent(currentPath);
            GdV02PrevV01BaselineFactory.WriteTemplate(templatePath);
            GdV02PrevV01BaselineFactory.WritePrevious(previousPath);

            var result = GdV02PrevV01PipelineRunner.Run(currentPath, templatePath, previousPath);

            result.Halted.Should().BeFalse();
            result.Findings.Should().BeEmpty(
                "every check must be silent on the clean mixed-version trio; unexpected: [{0}]",
                string.Join("; ", result.Findings.Select(f =>
                    $"[{f.Evaluation}] {f.Check} @ {f.CellAddresses}: {f.CheckResult}")));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}
