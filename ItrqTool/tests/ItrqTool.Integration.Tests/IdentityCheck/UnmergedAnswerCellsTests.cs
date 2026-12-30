using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireStructure;
using static ItrqTool.Integration.Tests.IdentityCheck.IdentityTemplateFixture;

namespace ItrqTool.Integration.Tests.IdentityCheck;

/// <summary>
/// An answer over several rows whose cells are not merged over them gets a Warning in the identity check, before
/// anybody fills in the template (user decision 2026-12-30, GD question 37).
/// </summary>
public sealed class UnmergedAnswerCellsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-unmerged-it", Guid.NewGuid().ToString("N"));

    public UnmergedAnswerCellsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private const string Text = "not merged over them";

    // Only the warnings about unmerged cells.
    private static IEnumerable<string> Warnings(Outcome o)
    {
        o.Result.Succeeded.Should().BeTrue(string.Join("; ", o.Result.Messages.Select(m => m.Text)));
        return o.Result.Messages.Where(m => m.Text.Contains(Text)).Select(m =>
        {
            m.Severity.Should().Be(MessageSeverity.Warning);
            return m.Text;
        });
    }

    private void Edit(string name, string sheet, Action<IXLWorksheet> edit)
    {
        using var wb = new XLWorkbook(Path.Combine(_dir, name));
        edit(wb.Worksheet(sheet));
        wb.Save();
    }

    private static void Merge(IXLWorksheet ws, int first, int last, params string[] columns)
    {
        foreach (var c in columns) ws.Range($"{c}{first}:{c}{last}").Merge();
    }

    // v01: G previous answer, H answer, L material change, O provided by. v02: M how-explanation, P provided by.
    [Theory]
    [InlineData("v01", "Q", "G H", "columns L and O are")]
    [InlineData("v01", "Q", "G H L", "column O is")]
    [InlineData("v01", "Q", "", "columns G, H, L and O are")]
    [InlineData("v01", "Q", "G H L O", null)]
    [InlineData("v02", "R", "G H", "columns L, M and P are")]
    [InlineData("v02", "R", "G H L M P", null)]
    public async Task Gd(string version, string xref, string merged, string? open)
    {
        var structure = GdStructureLoader.Load(StructureJson($"gd-{version}.json"), version);
        var sheet = structure.SheetName!;
        var row = structure.Sections![0].FirstDataRow;
        foreach (var name in new[] { "current.xlsx", "previous.xlsx" })
        {
            WriteGd(Path.Combine(_dir, name), structure, GdQuestions(structure));
            // The second answer's row becomes a second row of the first answer; last year's cells stay unmerged.
            Edit(name, sheet, ws =>
            {
                ws.Cell($"{xref}{row + 1}").Value = ws.Cell($"{xref}{row}").GetString();
                if (name == "current.xlsx")
                    Merge(ws, row, row + 1, merged.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            });
        }

        var o = await RunAsync("GeneralDataIdentityCheck", Path.Combine(_dir, "current.xlsx"), Path.Combine(_dir, "previous.xlsx"),
            $"gd-{version}.json", $"gd-{version}.json", _dir);

        Warnings(o).Should().Equal(open is null ? [] : new[]
        {
            $"current.xlsx, '{sheet}': G-{row:000}:A-01 covers rows {row} and {row + 1}, but {open} {Text}; " +
            $"only row {row} is used. Merge the cells.",
        });
    }

    [Theory]
    [InlineData("rlq", "RiskLevelQuestionIdentityCheck", true)]
    [InlineData("rlq", "RiskLevelQuestionIdentityCheck", false)]
    [InlineData("rlq-ed", "RiskLevelQuestionIdentityCheck", true)]
    [InlineData("rlq-ed", "RiskLevelQuestionIdentityCheck", false)]
    public async Task Rlq_ThreeRows(string questionnaire, string task, bool merged)
    {
        var file = $"{questionnaire}-v02.json";
        var structure = RlqStructureLoader.Load(StructureJson(file));
        var sheet = structure.SheetName!;
        var c = structure.Columns!;
        var row = structure.Sections![0]!.FirstDataRow!.Value;
        string[] columns = new[] { c.PreviousAnswer, c.PreviousAnswerHolding, c.PreviousAnswerEboe, c.Answer, c.AnswerHolding,
                c.AnswerEboe, c.MaterialChange, c.HowExplanation, c.ProvidedBy }
            .Where(x => x is not null).Select(x => x!.Column!).ToArray();
        columns.Should().HaveCount(structure.IsEd ? 9 : 5);
        foreach (var name in new[] { "current.xlsx", "previous.xlsx" })
        {
            WriteRlq(Path.Combine(_dir, name), structure, RlqQuestions(structure));
            Edit(name, sheet, ws =>
            {
                for (var r = row + 1; r <= row + 2; r++)
                    ws.Cell($"{c.XrefId!.Column}{r}").Value = ws.Cell($"{c.XrefId.Column}{row}").GetString();
                Merge(ws, row, row + 2, c.QuestionNumber!.Column!, c.Text!.Column!);
                // Merged over the first two of the three rows only, or over all three.
                if (name == "current.xlsx")
                    Merge(ws, row, merged ? row + 2 : row + 1, columns);
            });
        }

        var o = await RunAsync(task, Path.Combine(_dir, "current.xlsx"), Path.Combine(_dir, "previous.xlsx"), file, file, _dir);

        if (merged)
            Warnings(o).Should().BeEmpty();
        else
            Warnings(o).Should().ContainSingle().Which.Should()
                .Contain($"covers rows {row}, {row + 1} and {row + 2}, but columns {columns[0]}, ")
                .And.Contain($" and {columns[^1]} are {Text}; only row {row} is used.");
    }

    // The real templates (gitignored, must be present in the checkout's templates/ folder).
    [Theory]
    [InlineData("GeneralDataIdentityCheck", "gd-v02.json", "gd-v01.json", true)]
    [InlineData("RiskLevelQuestionIdentityCheck", "rlq-v02.json", "rlq-v01.json", false)]
    public async Task RealTemplates_NameNothingButQuestion37(string task, string current, string previous, bool question37)
    {
        string Template(string year) => Path.Combine(SolutionRoot(), "templates", $"ITRQ_RefYear{year}_CustomFormat_Template.xlsx");
        // Without the user's correction of the template, so that the test doesn't depend on it.
        var template = Path.Combine(_dir, "current.xlsx");
        File.Copy(Template("2025H2-2026H1"), template);
        Edit("current.xlsx", "General Data", ws =>
        {
            foreach (var c in new[] { "L", "M", "P" }) ws.Range($"{c}111:{c}112").Unmerge();
        });

        var o = await RunAsync(task, template, Template("2025"),
            WithTheTemplatesRows(current, template), WithTheTemplatesRows(previous, Template("2025")), _dir);

        Warnings(o).Should().Equal(question37
            ? ["current.xlsx, 'General Data': G-EN-11:A-01 covers rows 111 and 112, but columns L, M and P are " +
               "not merged over them; only row 111 is used. Merge the cells."]
            : Array.Empty<string>());
    }

    // The shipped structure file with the section rows of this template (found by the section names in the text column).
    private string WithTheTemplatesRows(string structureFile, string template)
    {
        var json = JsonNode.Parse(StructureJson(structureFile))!;
        using var wb = new XLWorkbook(template);
        var ws = wb.Worksheet(json["sheetName"]!.GetValue<string>());
        var text = json["columns"]!["text"]!["column"]!.GetValue<string>();
        var sections = json["sections"]!.AsArray();
        var headers = sections.Select(s => ws.Column(text).CellsUsed()
            .Single(c => c.GetString() == s!["expectedName"]!.GetValue<string>()).Address.RowNumber).ToList();
        var last = ws.Column(json["columns"]!["xrefId"]!["column"]!.GetValue<string>()).LastCellUsed()!.Address.RowNumber;
        for (var i = 0; i < headers.Count; i++)
        {
            sections[i]!["headerRow"] = headers[i];
            sections[i]!["firstDataRow"] = headers[i] + 1;
            sections[i]!["lastDataRow"] = i + 1 < headers.Count ? headers[i + 1] - 1 : last;
        }
        var path = Path.Combine(_dir, structureFile);
        File.WriteAllText(path, json.ToJsonString());
        return path;
    }
}
