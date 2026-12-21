using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV02PrevV01;

namespace ItrqTool.Integration.Tests.GdV01;

/// <summary>
/// Exact-set proofs for <c>static-cell.reference-text-altered</c> in both GD validations: only the response's question
/// text (column D) is changed. The clean trio has Q1 at row 4 and Q2 at rows 11–12.
/// </summary>
public sealed class GdQuestionTextAlteredPerturbationTests
{
    private static GdV01ExpectedFinding Altered(string address, string result) =>
        new(ValidationCheck.FrozenValue, FindingEvaluation.Warning, address, result);

    private static void Edit(string path, Action<IXLWorksheet> edit)
    {
        using var wb = new XLWorkbook(path);
        edit(wb.Worksheets.First());
        wb.Save();
    }

    private static IReadOnlyList<ValidationFinding> Run(
        string version, Action<IXLWorksheet> editCurrent, Action<IXLWorksheet, string>? editAll = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-gd-text-altered", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            var previous = Path.Combine(dir, "previous.xlsx");
            var v01 = version == "v01";
            if (v01)
            {
                GdV01BaselineFactory.WriteCurrent(current);
                GdV01BaselineFactory.WriteTemplate(template);
                GdV01BaselineFactory.WritePrevious(previous);
            }
            else
            {
                GdV02PrevV01BaselineFactory.WriteCurrent(current);
                GdV02PrevV01BaselineFactory.WriteTemplate(template);
                GdV02PrevV01BaselineFactory.WritePrevious(previous);
            }
            if (editAll is not null)
            {
                Edit(current,  ws => editAll(ws, v01 ? "Q" : "R"));
                Edit(template, ws => editAll(ws, v01 ? "Q" : "R"));
                Edit(previous, ws => editAll(ws, "Q"));
            }
            Edit(current, editCurrent);

            var result = v01
                ? GdV01PipelineRunner.Run(GdV01BaselineFactory.Config(), current, template, previous)
                : GdV02PrevV01PipelineRunner.Run(GdV02PrevV01BaselineFactory.Config(), GdV02PrevV01BaselineFactory.PreviousConfig(),
                    current, template, previous);
            result.Halted.Should().BeFalse();
            return result.Findings;
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // A second question id below Q2 without a text of its own: it shares Q2's text cell D11.
    private static void AddQ3SharingTheTextOfQ2(IXLWorksheet ws, string xref)
    {
        ws.Cell(13, xref).Value = "Q3";
        ws.Cell(13, "H").Value  = 1;
        ws.Cell(13, "L").Value  = "Yes";
        ws.Cell(13, "H").CreateDataValidation().WholeNumber.EqualOrGreaterThan(0);
        ws.Cell(13, "L").CreateDataValidation().List("\"Yes,No\"");
        if (xref == "R") ws.Cell(13, "M").Value = "Because.";
    }

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void ChangedText_OneWarningAtTheTextCell(string version) =>
        GdV01Assert.Exactly(Run(version, ws => ws.Cell(11, "D").Value = "Q2 text, changed"),
            Altered("D11", "question text.\nExpected (template): Q2·text\nActual (response): Q2·text,·changed"));

    // The parser then gives Q2 no text: Q1's text stands in another section.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void EmptiedTextCell_OneWarning(string version) =>
        GdV01Assert.Exactly(Run(version, ws => ws.Cell(11, "D").Value = Blank.Value),
            Altered("D11", "Expected (template): Q2·text\nActual (response): (empty)"));

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void TextSharedByTwoQuestionIds_OneWarning(string version)
    {
        Run(version, _ => { }, AddQ3SharingTheTextOfQ2).Should().BeEmpty("the trio with Q3 is clean");

        GdV01Assert.Exactly(Run(version, ws => ws.Cell(11, "D").Value = "Changed", AddQ3SharingTheTextOfQ2),
            Altered("D11", "Actual (response): Changed"));
    }

    // The question above keeps its text, which must not be quoted as the emptied cell's.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void EmptiedTextCell_BelowAnotherQuestion_DoesNotQuoteTheNeighbour(string version)
    {
        static void WithOwnText(IXLWorksheet ws, string xref)
        {
            AddQ3SharingTheTextOfQ2(ws, xref);
            ws.Cell(13, "D").Value = "Q3 text";
        }

        GdV01Assert.Exactly(Run(version, ws => ws.Cell(13, "D").Value = Blank.Value, WithOwnText),
            Altered("D13", "Expected (template): Q3·text\nActual (response): (empty)"));
    }
}
