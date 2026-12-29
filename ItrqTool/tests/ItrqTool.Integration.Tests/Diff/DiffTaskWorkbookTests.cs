using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Infrastructure;
using ItrqTool.Infrastructure.Reporting;
using ItrqTool.Tasks;

namespace ItrqTool.Integration.Tests.Diff;

/// <summary>
/// The diff tasks on real workbooks, with the production reader and report writers. The workbooks are built
/// like the auditor's empty ones: placeholders in the answer cells, blank cells that only hold a rule, merged
/// cells, dropdown items on another sheet. Every kind of change occurs once, and the report data must hold
/// exactly these changes.
/// </summary>
public sealed partial class DiffTaskWorkbookTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "ItrqTool-diff-workbooks", Guid.NewGuid().ToString("N"));

    public DiffTaskWorkbookTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    // ── CLQ ───────────────────────────────────────────────────────────────────

    private const string ClqLayout =
        """{"sheetName":"Q","textColumn":"C","inputColumn":"D","chapterRows":[3],"sectionRows":["4:5-14"],"additionalColumns":{"strengths":"E"}}""";

    private static readonly string[] ClqQuestions =
    [
        "1.1) Is the ICT strategy approved by the management body?", "1.2) Are access rights reviewed at least once a year?",
        "1.3) Do penetration tests cover critical systems?", "1.4) Has a backup been restored successfully?",
        "1.5) How are suppliers monitored during the contract?", "1.6) Which logs are kept for forensic purposes?",
        "1.7) Does the audit function report findings?", "1.8) Who owns the data classification scheme?",
        "1.9) When was the crisis plan last exercised?", "1.10) Were change windows respected in production?",
    ];

    private static void ClqSheet(IXLWorksheet ws)
    {
        ws.Cell("C2").Value = "Questions";
        ws.Cell("C3").Value = "Governance";
        ws.Cell("C4").Value = "Strategy";
        ws.Range("E5:E14").Merge();
        ws.Cell("E5").Value = "< Strengths >";
        for (int i = 0; i < ClqQuestions.Length; i++)
        {
            ws.Cell(5 + i, 3).Value = ClqQuestions[i];
            ws.Cell(5 + i, 4).Value = "< Maturity Level >";
            ws.Cell(5 + i, 4).CreateDataValidation().List("\"1,2,3,4\"", true);
        }
    }

    [Fact]
    public async Task Clq_EveryKindOfChange_IsReportedExactlyOnce()
    {
        var run = await Run("clq", ClqLayout, ClqLayout, ClqSheet, ws =>
        {
            ClqSheet(ws);
            ws.Cell("C6").Value = "1.2) Are access rights reviewed at least twice a year?";
            ws.Cell("C7").Value = ClqQuestions[2] + " ";
            ws.Cell("C8").Value = "1.44) Has a backup been restored successfully?";
            ws.Cell("D9").Value = "< Level >";
            ws.Cell("D10").GetDataValidation().List("\"1,2,3,4,5\"", true);
            ws.Range("D11").AddConditionalFormat().WhenContains("<").Fill.SetBackgroundColor(XLColor.Yellow);
            ws.Range("D11").AddConditionalFormat().WhenIsBlank().Fill.SetBackgroundColor(XLColor.Red);
            ws.Cell("E5").Value = "< Strengths and more >";
            ws.Cell("H8").Value = "new internal column";
            ws.Workbook.AddWorksheet("Losses");
        });

        Changes(run.Questions!).Should().BeEquivalentTo(
            "5: strengths E5>E5 T", "6: text", "7: text", "8: number", "9: Answer D9>D9 T",
            "10: Answer D10>D10 DV", "11: Answer D11>D11 CF");
        var data = run.Questions!;
        data.Unchanged.Select(u => u.CurrentRowNumber).Should().Equal(12, 13, 14);
        data.Added.Should().BeEmpty();
        data.Removed.Should().BeEmpty();
        data.Renames.Should().BeEmpty();
        data.Changed.Single(c => c.CurrentRowNumber == 7).NewText.Should().Be(ClqQuestions[2] + " ", "the added space must be visible");
        data.Changed.Single(c => c.CurrentRowNumber == 11).CellChanges[0].NewCfDisplay.Should().Be("text contains \"<\"; blank");
        data.Notices.Should().Equal(
            "Previous workbook, sheet 'Q': not compared: content outside the sections (row 2).",
            "Current workbook, sheet 'Q': not compared: content outside the sections (row 2); " +
            "content or rules in columns the layout file does not name (column H).",
            "Sheets that only the current workbook has: 'Losses'.");
        run.Result.Messages.Should().OnlyContain(m => m.Severity == MessageSeverity.Info);
        run.Result.Messages.Select(m => m.Text).Should().Contain(data.Notices);
    }

    // ── RLQ ───────────────────────────────────────────────────────────────────

    private const string RlqLayout =
        """{"sheetName":"Q","numberColumn":"B","textColumn":"C","inputColumn":"D","explanationColumn":"E","sectionRows":["3:4-8","9:10-12"],"additionalColumns":{"materialChange":"F","overallRiskLevel":"G"}}""";

    // One more column in front of the overall risk level.
    private const string RlqLayoutMoved =
        """{"sheetName":"Q","numberColumn":"B","textColumn":"C","answerColumn":"D","explanationColumn":"E","sectionRows":["3:4-9","10:11-12"],"additionalColumns":{"materialChange":"F","overallRiskLevel":"H"}}""";

    private static void RlqRow(IXLWorksheet ws, int row, string number, string text)
    {
        ws.Cell(row, 2).Value = number;
        ws.Cell(row, 3).Value = text;
        ws.Cell(row, 4).Value = "< e.g. 30 >";
        ws.Cell(row, 4).CreateDataValidation().WholeNumber.EqualOrGreaterThan(0);
        ws.Cell(row, 5).Value = "< Please explain. >";
        ws.Cell(row, 6).Value = "No";
        ws.Cell(row, 6).CreateDataValidation().List("\"No,Yes\"", true);
    }

    [Fact]
    public async Task Rlq_EveryKindOfChange_IsReportedExactlyOnce()
    {
        const string firms = "How many external companies have access?", outage = "What was the longest outage in hours?",
            cause = "What was the main root cause?", phones = "Which mobile devices were lost?", spam = "Did phishing succeed?",
            projects = "How many projects are delayed?", budget = "Is the project budget exceeded?", staff = "Are project roles vacant?";
        static void Risk(IXLWorksheet ws, string column, int first, int last)
        {
            ws.Range($"{column}{first}:{column}{last}").Merge();
            ws.Cell($"{column}{first}").Value = "< Select >";
            ws.Cell($"{column}{first}").CreateDataValidation().List("\"1,2,3,4\"", true);
        }
        static void Items(IXLWorksheet ws, string last)
        {
            var lists = ws.Workbook.AddWorksheet("Lists");
            lists.Cell("A1").Value = "Human error";
            lists.Cell("A2").Value = last;
            ws.Cell("D6").GetDataValidation().List(lists.Range("A1:A2"), true);
        }

        var run = await Run("rlq", RlqLayout, RlqLayoutMoved, ws =>
        {
            ws.Cell("C3").Value = "Security";
            RlqRow(ws, 4, "1", firms); RlqRow(ws, 5, "2", outage); RlqRow(ws, 6, "3", cause); RlqRow(ws, 7, "4", phones); RlqRow(ws, 8, "5", spam);
            Items(ws, "Cyber attack");
            Risk(ws, "G", 4, 8);
            ws.Cell("C9").Value = "Change";
            RlqRow(ws, 10, "6", projects); RlqRow(ws, 11, "7", budget); RlqRow(ws, 12, "8", staff);
            Risk(ws, "G", 10, 12);
        }, ws =>
        {
            ws.Cell("C3").Value = "Security";
            RlqRow(ws, 4, "1", firms); RlqRow(ws, 5, "2", outage); RlqRow(ws, 6, "3", cause); RlqRow(ws, 7, "4", phones);
            RlqRow(ws, 8, "4a", "Please estimate the financial damage.");
            ws.Cell("D4").Value = "< # of firms e.g. 30 >";
            ws.Cell("E5").Value = "< Please explain why. >";
            Items(ws, "Third party failure");
            ws.Cell("F7").GetDataValidation().List("\"No,Yes,Unknown\"", true);
            RlqRow(ws, 9, "7", budget);
            Risk(ws, "H", 4, 9);
            ws.Range("H4").AddConditionalFormat().WhenIsBlank().Fill.SetBackgroundColor(XLColor.Red);
            ws.Cell("C10").Value = "Change";
            RlqRow(ws, 11, "6", projects); RlqRow(ws, 12, "8", staff);
            Risk(ws, "H", 11, 12);
        });

        var data = run.Questions!;
        Changes(data).Should().BeEquivalentTo(
            "4: Answer D4>D4 T", "4: overallRiskLevel G4>H4 CF",
            "5: explanation", "6: Answer D6>D6 DV", "7: materialChange F7>F7 DV",
            "9: section Change>Security");
        data.Changed.Single(c => c.CurrentRowNumber == 6).CellChanges[0].NewDvDisplay.Should().Contain("Third party failure");
        data.Added.Should().ContainSingle().Which.Explanation.Should().Be("< Please explain. >");
        data.Removed.Should().ContainSingle().Which.QuestionText.Should().Be(spam);
        data.Unchanged.Select(u => u.CurrentRowNumber).Should().Equal(11, 12);
        data.Notices.Should().BeEmpty();
        run.Result.Messages.Should().OnlyContain(m => m.Severity == MessageSeverity.Info);
    }

    [Fact]
    public async Task Rlq_RenamedSection_IsNamedOnce()
    {
        static Action<IXLWorksheet> Sheet(string section) => ws =>
        {
            ws.Cell("C3").Value = section;
            RlqRow(ws, 4, "1", "How many changes were made?");
            RlqRow(ws, 5, "2", "What is the main reason for downtime?");
        };
        const string layout = """{"sheetName":"Q","numberColumn":"B","textColumn":"C","inputColumn":"D","explanationColumn":"E","sectionRows":["3:4-5"],"additionalColumns":{"materialChange":"F"}}""";

        var data = (await Run("rlq", layout, layout, Sheet("IT change risk"), Sheet("ICT project risk"))).Questions!;

        data.Renames.Should().Equal(new HtmlDiffRename("Section", "IT change risk", "ICT project risk", 2));
        data.Changed.Should().BeEmpty();
        data.Unchanged.Should().HaveCount(2).And.OnlyContain(u => u.PreviousSection == "IT change risk");
    }

    [Fact]
    public async Task Rlq_UnreadableDropdownReference_IsAWarning()
    {
        static void Sheet(IXLWorksheet ws)
        {
            ws.Cell("C3").Value = "Security";
            RlqRow(ws, 4, "1", "What was the main root cause?");
            ws.Cell("D4").GetDataValidation().List("NoSuchName", true);
        }

        var run = await Run("rlq", RlqLayoutOneRow, RlqLayoutOneRow, Sheet, Sheet);

        run.Result.Messages.Where(m => m.Severity == MessageSeverity.Warning).Should().HaveCount(2)
            .And.OnlyContain(m => m.Text.Contains("NoSuchName") && m.Text.Contains("only the reference itself"));
        run.Questions!.Notices.Should().Contain(n => n.Contains("NoSuchName"));
    }

    private const string RlqLayoutOneRow =
        """{"sheetName":"Q","numberColumn":"B","textColumn":"C","inputColumn":"D","explanationColumn":"E","sectionRows":["3:4-4"]}""";

    [Fact]
    public async Task UnknownFieldInTheLayoutFile_StopsTheTask()
    {
        var run = await Run("rlq", RlqLayoutOneRow, RlqLayoutOneRow.Replace("explanationColumn", "explanationColum"),
            ws => { }, ws => { }, succeeds: false);

        run.Result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().Contain("'explanationColum'").And.Contain("layout-current.json");
        run.Questions.Should().BeNull();
    }

    // ── General Data ──────────────────────────────────────────────────────────

    private const string GdLayout =
        """{"sheetName":"Q","numberColumn":"B","textColumn":"C","answerColumns":["D","E"],"explanationColumn":"G","sectionRows":["3:4(2),6(2),8,9,10"],"additionalColumns":{"materialChange":"H"}}""";

    private static void GdSheet(IXLWorksheet ws, bool leftoverRule)
    {
        ws.Cell("C3").Value = "Financials";
        void Row(int row, string number, string text, string answer)
        {
            ws.Cell(row, 2).Value = number;
            ws.Cell(row, 3).Value = text;
            ws.Cell(row, 4).Value = answer;
            ws.Cell(row, 7).Value = "< Please comment. >";
        }
        Row(4, "17", "What are the total ICT expenses?", "< total >"); Row(5, "17a", "", "< of which cloud >");
        Row(6, "18", "How many employees work in ICT?", "< FTE >"); Row(7, "18a", "", "< external >");
        Row(8, "19", "Name the most important suppliers.", "< names >");
        Row(9, "20", "Is there a data centre abroad?", "< Yes / No >");
        Row(10, "21", "When did the last merger close?", "< date >");
        ws.Range("C6:C7").Merge();
        if (leftoverRule)
            ws.Cell("C7").CreateDataValidation().List("\"left,over\"", true);   // covered: has no effect
        ws.Cell("E8").CreateDataValidation().List("\"alpha,beta\"", true);  // blank cell with a rule
        for (int row = 4; row <= 10; row++)
        {
            ws.Cell(row, 8).Value = "No";
            ws.Cell(row, 8).CreateDataValidation().List("\"No,Yes\"", true);
        }
    }

    [Fact]
    public async Task Gd_EveryKindOfChange_IsReportedExactlyOnce()
    {
        var run = await Run("gd", GdLayout, GdLayout, ws => GdSheet(ws, leftoverRule: true), ws =>
        {
            GdSheet(ws, leftoverRule: false);
            ws.Cell("C5").Value = "Of which: cloud expenses";
            ws.Cell("B7").Value = "18b";
            ws.Cell("E8").GetDataValidation().List("\"alpha,gamma\"", true);
            ws.Cell("G9").Value = "< please comment. >";
            ws.Cell("H10").GetDataValidation().List("\"No,Yes,Unknown\"", true);
        });

        var data = run.GeneralData!;
        data.Changed.SelectMany(c =>
                c.AnswerCellChanges.Select(a => $"{c.CurrentRowNumber}: {a.Column}+{a.RowOffset} {Kinds(a.TextChanged, a.DvChanged, a.CfChanged)}")
                .Concat(c.ExplanationCellChanges.Select(e => $"{c.CurrentRowNumber}: explanation+{e.RowOffset} {Kinds(e.TextChanged, e.DvChanged, e.CfChanged)}"))
                .Concat((c.OtherCellChanges ?? []).Select(o => $"{c.CurrentRowNumber}: {Cell(o)}"))
                .Concat(c.TextChanged || c.NumberChanged || c.SectionChanged ? [$"{c.CurrentRowNumber}: question"] : []))
            .Should().BeEquivalentTo(
                "4: Question text >C5 T", "6: Number B7>B7 T", "8: E+0 DV", "9: explanation+0 T", "10: materialChange H10>H10 DV");
        data.Changed.Single(c => c.CurrentRowNumber == 8).AnswerCellChanges[0].NewDvDisplay.Should().Be("List: alpha | gamma");
        data.Added.Should().BeEmpty();
        data.Removed.Should().BeEmpty();
        data.Unchanged.Should().BeEmpty();
        data.Notices.Should().BeEmpty();
        run.Result.Messages.Should().OnlyContain(m => m.Severity == MessageSeverity.Info);
        (data.PreviousExplanationColumn, data.CurrentExplanationColumn).Should().Be(("G", "G"));
    }

    // ── CellRangeDiff ─────────────────────────────────────────────────────────

    [Fact]
    public async Task CellRange_ItemsBehindAReferenceAndFurtherFormats_AreReported()
    {
        static void Sheet(IXLWorksheet ws, string item)
        {
            var lists = ws.Workbook.AddWorksheet("Lists");
            lists.Cell("A1").Value = "Human error";
            lists.Cell("A2").Value = item;
            ws.Cell("D4").CreateDataValidation().List(lists.Range("A1:A2"), true);
            ws.Range("D5").AddConditionalFormat().WhenIsBlank().Fill.SetBackgroundColor(XLColor.Red);
            ws.Cell("D6").Value = "same";
        }
        var writer = new CellRangeCapture();
        var result = await new CellRangeDiffTask(Reader(), writer, NullLogger<CellRangeDiffTask>.Instance).ExecuteAsync(
            Context(new()
            {
                ["file1Path"] = Book("previous.xlsx", ws => Sheet(ws, "Cyber attack")),
                ["file2Path"] = Book("current.xlsx", ws =>
                {
                    Sheet(ws, "Third party failure");
                    ws.Range("D5").AddConditionalFormat().WhenContains("<").Fill.SetBackgroundColor(XLColor.Yellow);
                }),
                ["sheet1Name"] = "Q", ["sheet2Name"] = "Q", ["ranges"] = "D4:D6", ["compareScope"] = "ValueAndDvCf",
            }), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        writer.Data!.Changed.Select(c => $"{c.Address} {Kinds(c.TextChanged, c.DvChanged, c.CfChanged)}")
            .Should().Equal("D4 DV", "D5 CF");
        writer.Data.Unchanged.Should().ContainSingle();
    }

    // ── Harness ───────────────────────────────────────────────────────────────

    private static string Kinds(bool text, bool dv, bool cf)
        => string.Join("+", new[] { text ? "T" : null, dv ? "DV" : null, cf ? "CF" : null }.Where(k => k is not null));

    private static string Cell(HtmlDiffCellChange c)
        => $"{c.Role} {c.PreviousAddress}>{c.CurrentAddress} {Kinds(c.TextChanged, c.DvChanged, c.CfChanged)}";

    private static IEnumerable<string> Changes(HtmlDiffReportData data) => data.Changed.SelectMany(c =>
    {
        var changes = c.CellChanges.Select(Cell).ToList();
        if (c.TextChanged) changes.Add("text");
        if (c.NumberChanged) changes.Add("number");
        if (c.ExplanationChanged) changes.Add("explanation");
        if (c.SectionChanged) changes.Add($"section {c.Section}>{c.CurrentSection}");
        if (c.ChapterChanged) changes.Add($"chapter {c.Chapter}>{c.CurrentChapter}");
        return changes.Select(change => $"{c.CurrentRowNumber}: {change}");
    });

    private static ClosedXmlExcelStructureReader Reader() => new(NullLogger<ClosedXmlExcelStructureReader>.Instance);

    private Action<string>? _afterSaving;

    private string Book(string name, Action<IXLWorksheet> build)
    {
        var path = Path.Combine(_dir, name);
        using var wb = new XLWorkbook();
        build(wb.AddWorksheet("Q"));
        wb.SaveAs(path);
        _afterSaving?.Invoke(path);
        return path;
    }

    private string Layout(string name, string json)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, json);
        return path;
    }

    private async Task<(TaskResult Result, HtmlDiffReportData? Questions, HtmlDiffGeneralDataReportData? GeneralData)> Run(
        string diff, string previousLayout, string currentLayout,
        Action<IXLWorksheet> previous, Action<IXLWorksheet> current, bool succeeds = true)
    {
        var writer = new Capture();
        IWorkflowTask task = diff switch
        {
            "clq" => new ControlLevelQuestionDiffTask(Reader(), writer, NullLogger<ControlLevelQuestionDiffTask>.Instance),
            "rlq" => new RiskLevelQuestionDiffTask(Reader(), writer, NullLogger<RiskLevelQuestionDiffTask>.Instance),
            _ => new GeneralDataDiffTask(Reader(), writer, NullLogger<GeneralDataDiffTask>.Instance),
        };
        var result = await task.ExecuteAsync(Context(new()
        {
            ["previousWorkbookFullFilename"] = Book("previous.xlsx", previous),
            ["currentWorkbookFullFilename"] = Book("current.xlsx", current),
            ["previousConfigurationFullFilename"] = Layout("layout-previous.json", previousLayout),
            ["currentConfigurationFullFilename"] = Layout("layout-current.json", currentLayout),
        }), CancellationToken.None);

        result.Succeeded.Should().Be(succeeds, string.Join("; ", result.Messages.Select(m => m.Text)));
        if (succeeds) File.Exists(Path.Combine(_dir, "report.html")).Should().BeTrue();
        return (result, writer.Questions, writer.GeneralData);
    }

    private TaskExecutionContext Context(Dictionary<string, string> parameters) =>
        new("diff", new Dictionary<string, string>(),
            new Dictionary<string, string> { ["report"] = Path.Combine(_dir, "report.html") },
            NullLogger.Instance, _dir)
        {
            Parameters = new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase)
        };

    // Keeps the data and writes the report with the production writer.
    private sealed class Capture : IHtmlReportWriter, IHtmlGeneralDataDiffReportWriter
    {
        public HtmlDiffReportData? Questions { get; private set; }
        public HtmlDiffGeneralDataReportData? GeneralData { get; private set; }

        public void WriteReport(HtmlDiffReportData data, string filePath)
        {
            Questions = data;
            new HtmlQuestionDiffReportWriter().WriteReport(data, filePath);
        }

        public void WriteReport(HtmlDiffGeneralDataReportData data, string filePath)
        {
            GeneralData = data;
            new HtmlGeneralDataDiffReportWriter().WriteReport(data, filePath);
        }
    }

    private sealed class CellRangeCapture : IHtmlCellRangeDiffReportWriter
    {
        public HtmlDiffCellRangeReportData? Data { get; private set; }

        public void WriteReport(HtmlDiffCellRangeReportData data, string filePath)
        {
            Data = data;
            new HtmlCellRangeDiffReportWriter().WriteReport(data, filePath);
        }
    }
}
