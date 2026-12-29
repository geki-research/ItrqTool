using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain;

namespace ItrqTool.Integration.Tests.Diff;

/// <summary>Changes that are easily missed or wrongly reported, one per test.</summary>
public sealed partial class DiffTaskWorkbookTests
{
    private const string RlqFourToSix =
        """{"sheetName":"Q","numberColumn":"B","textColumn":"C","inputColumn":"D","explanationColumn":"E","sectionRows":["3:4-6"],"additionalColumns":{"risk":"G"}}""";
    private const string RlqFourToSeven =
        """{"sheetName":"Q","numberColumn":"B","textColumn":"C","inputColumn":"D","explanationColumn":"E","sectionRows":["3:4-7"],"additionalColumns":{"risk":"G"}}""";
    private const string RlqFiveToSeven =
        """{"sheetName":"Q","numberColumn":"B","textColumn":"C","inputColumn":"D","explanationColumn":"E","sectionRows":["4:5-7"],"additionalColumns":{"risk":"G"}}""";

    private static readonly string[] Texts =
        ["How many external companies have access?", "What was the longest outage in hours?", "Which mobile devices were lost?"];

    private static void Rows(IXLWorksheet ws, int first, params string[] texts)
    {
        ws.Cell(first - 1, 3).Value = "Security";
        for (int i = 0; i < texts.Length; i++)
        {
            ws.Cell(first + i, 3).Value = texts[i];
            ws.Cell(first + i, 4).Value = "< e.g. 30 >";
        }
    }

    private async Task<string[]> RlqChanges(Action<IXLWorksheet> previous, Action<IXLWorksheet> current,
        string previousLayout = RlqFourToSix, string currentLayout = RlqFourToSix)
        => Changes((await Run("rlq", previousLayout, currentLayout, previous, current)).Questions!).ToArray();

    // ── Rules on the question's own cells ─────────────────────────────────────

    [Fact]
    public async Task Rlq_RulesOnNumberAndText_AreCompared()
        => (await RlqChanges(ws => Rows(ws, 4, Texts), ws =>
        {
            Rows(ws, 4, Texts);
            ws.Cell("C5").CreateDataValidation().List("\"a,b\"", true);
            ws.Range("B6").AddConditionalFormat().WhenIsBlank().Fill.SetBackgroundColor(XLColor.Red);
        })).Should().BeEquivalentTo("5: Question text C5>C5 DV", "6: Number B6>B6 CF");

    [Fact]
    public async Task Clq_RuleOnTheText_IsCompared()
    {
        var data = (await Run("clq", ClqLayout, ClqLayout, ClqSheet, ws =>
        {
            ClqSheet(ws);
            ws.Range("C6").AddConditionalFormat().WhenContains("rights").Fill.SetBackgroundColor(XLColor.Red);
        })).Questions!;

        Changes(data).Should().Equal("6: Question text C6>C6 CF");
        data.Unchanged.SelectMany(u => u.Cells).Should().NotContain(c => c.Role == "Question text", "a cell without a rule has nothing to show");
    }

    [Fact]
    public async Task Gd_RulesOnNumberAndTextOfTheFirstRow_AreCompared()
    {
        var data = (await Run("gd", GdLayout, GdLayout, ws => GdSheet(ws, false), ws =>
        {
            GdSheet(ws, false);
            ws.Cell("C8").CreateDataValidation().List("\"a,b\"", true);
            ws.Range("B9").AddConditionalFormat().WhenIsBlank().Fill.SetBackgroundColor(XLColor.Red);
        })).GeneralData!;

        data.Changed.SelectMany(c => c.OtherCellChanges!).Select(Cell)
            .Should().Equal("Question text C8>C8 DV", "Number B9>B9 CF");
    }

    // ── One merged cell for several questions ─────────────────────────────────

    private static void Risk(IXLWorksheet ws, int first, int last, string text = "< Select >", string items = "1,2,3,4")
    {
        ws.Range($"G{first}:G{last}").Merge();
        ws.Cell($"G{first}").Value = text;
        ws.Cell($"G{first}").CreateDataValidation().List($"\"{items}\"", true);
    }

    [Fact]
    public async Task MergedColumn_NewOrRemovedFirstQuestion_IsNoChangeOfIt()
    {
        void Three(IXLWorksheet ws) { Rows(ws, 4, Texts); Risk(ws, 4, 6); }
        void Four(IXLWorksheet ws) { Rows(ws, 4, ["Is there an inventory of all servers?", .. Texts]); Risk(ws, 4, 7); }

        (await RlqChanges(Three, Four, RlqFourToSix, RlqFourToSeven)).Should().BeEmpty();
        (await RlqChanges(Four, Three, RlqFourToSeven, RlqFourToSix)).Should().BeEmpty();
    }

    [Fact]
    public async Task MergedColumn_ChangedRule_IsReportedOnce_AlsoWithANewFirstQuestion()
        => (await RlqChanges(
            ws => { Rows(ws, 4, Texts); Risk(ws, 4, 6); },
            ws => { Rows(ws, 4, ["Is there an inventory of all servers?", .. Texts]); Risk(ws, 4, 7, items: "1,2,3,4,5"); },
            RlqFourToSix, RlqFourToSeven)).Should().Equal("5: risk G4>G4 DV");

    [Fact]
    public async Task MergedColumn_SplitIntoOneCellPerQuestion_ReportsTheCellsThatDiffer()
        => (await RlqChanges(
            ws => { Rows(ws, 4, Texts); Risk(ws, 4, 6); },
            ws =>
            {
                Rows(ws, 4, Texts);
                foreach (int row in new[] { 4, 5, 6 })
                {
                    ws.Cell(row, 7).Value = row == 6 ? "< Other >" : "< Select >";
                    ws.Cell(row, 7).CreateDataValidation().List("\"1,2,3,4\"", true);
                }
            })).Should().Equal("6: risk G4>G6 T");

    // ── Rules that stand elsewhere ────────────────────────────────────────────

    private static void RelativeRules(IXLWorksheet ws, int first, string dvCell, string cfCell)
    {
        Rows(ws, first, Texts);
        ws.Range($"D{first}:D{first + 2}").CreateDataValidation().Custom($"LEN({dvCell})<=500");
        ws.Range($"D{first}:D{first + 2}").AddConditionalFormat().WhenIsTrue($"LEN({cfCell})=0").Fill.SetBackgroundColor(XLColor.Red);
    }

    [Fact]
    public async Task RelativeFormulas_OneRowLower_AreTheSameRules()
        => (await RlqChanges(ws => RelativeRules(ws, 4, "D4", "D4"), ws => RelativeRules(ws, 5, "D5", "D5"),
            RlqFourToSix, RlqFiveToSeven)).Should().BeEmpty();

    [Fact]
    public async Task RelativeFormula_ThatPointsAtAnotherCell_IsAChange_AndReadsDifferently()
    {
        var data = (await Run("rlq", RlqFourToSix, RlqFiveToSeven,
            ws => RelativeRules(ws, 4, "D4", "D4"), ws => RelativeRules(ws, 5, "D4", "D5"))).Questions!;

        Changes(data).Should().Equal("5: Answer D4>D5 DV", "6: Answer D5>D6 DV", "7: Answer D6>D7 DV");
        var change = data.Changed[0].CellChanges[0];
        change.OldDvDisplay.Should().NotBe(change.NewDvDisplay);
    }

    // ── What lies outside ─────────────────────────────────────────────────────

    [Fact]
    public async Task RulesWithoutTexts_AreNamedInTheNotice()
    {
        var data = (await Run("rlq", RlqFourToSix, RlqFourToSix, ws => Rows(ws, 4, Texts), ws =>
        {
            Rows(ws, 4, Texts);
            ws.Range("H4:H6").CreateDataValidation().List("\"a,b\"", true);
            ws.Range("BC5:BC5").CreateDataValidation().List("\"a,b\"", true);
            ws.Range("D7:D8").CreateDataValidation().List("\"a,b\"", true);
        })).Questions!;

        data.Changed.Should().BeEmpty();
        data.Notices.Should().Equal("Current workbook, sheet 'Q': not compared: rules outside the sections (row 7-8); " +
                                    "content or rules in columns the layout file does not name (column H, right of AZ).");
    }

    // ── Dropdown items ────────────────────────────────────────────────────────

    [Theory]
    [InlineData("\"< 100k$,> 100k$\"", "\"< 100K$,> 100K$\"", true)]     // "$" in an inline list: no reference, case counts
    [InlineData("\"< 100k$,> 100k$\"", "\"> 100k$,< 100k$\"", false)]
    public async Task InlineListWithADollarSign_IsComparedAsAList(string before, string after, bool changed)
    {
        void Sheet(IXLWorksheet ws, string list) { Rows(ws, 4, Texts); ws.Cell("D4").CreateDataValidation().List(list, true); }

        var run = await Run("rlq", RlqFourToSix, RlqFourToSix, ws => Sheet(ws, before), ws => Sheet(ws, after));

        Changes(run.Questions!).Should().Equal(changed ? ["4: Answer D4>D4 DV"] : []);
        run.Result.Messages.Should().NotContain(m => m.Severity == MessageSeverity.Warning);
    }

    [Fact]
    public async Task ListFromAFormula_IsAWarning()
    {
        static void Sheet(IXLWorksheet ws)
        {
            Rows(ws, 4, Texts);
            ws.Cell("D4").CreateDataValidation().List("INDIRECT(SUBSTITUTE(F5,\" \",\"\"))", true);
        }
        var run = await Run("rlq", RlqFourToSix, RlqFourToSix, Sheet, Sheet);

        run.Result.Messages.Where(m => m.Severity == MessageSeverity.Warning).Should().HaveCount(2)
            .And.OnlyContain(m => m.Text.Contains("INDIRECT"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpaceBehindAListItem_IsAChange(bool named)
    {
        void Sheet(IXLWorksheet ws, string item)
        {
            Rows(ws, 4, Texts);
            var lists = ws.Workbook.AddWorksheet("Lists (2)");
            lists.Cell("A1").Value = item;
            lists.Cell("A2").Value = "No";
            if (named) ws.Workbook.DefinedNames.Add("Items", lists.Range("A1:A2"));
            if (named) ws.Cell("D4").CreateDataValidation().List("Items", true);
            else ws.Cell("D4").CreateDataValidation().List(lists.Range("A1:A2"), true);
        }
        var run = await Run("rlq", RlqFourToSix, RlqFourToSix, ws => Sheet(ws, "Yes"), ws => Sheet(ws, "Yes "));

        Changes(run.Questions!).Should().Equal("4: Answer D4>D4 DV");
        run.Result.Messages.Should().NotContain(m => m.Severity == MessageSeverity.Warning);
    }

    // ── Conditional formats with more than two values ─────────────────────────

    [Fact]
    public async Task IconSetTopAndColourScale_AreComparedCompletely()
    {
        static void Sheet(IXLWorksheet ws, int icon, bool bottom, int middle)
        {
            Rows(ws, 4, Texts);
            ws.Range("D4").AddConditionalFormat().IconSet(XLIconSetStyle.ThreeTrafficLights1)
                .AddValue(XLCFIconSetOperator.EqualOrGreaterThan, 0, XLCFContentType.Percent)
                .AddValue(XLCFIconSetOperator.EqualOrGreaterThan, 33, XLCFContentType.Percent)
                .AddValue(XLCFIconSetOperator.EqualOrGreaterThan, icon, XLCFContentType.Percent);
            var top = ws.Range("D5").AddConditionalFormat();
            (bottom ? top.WhenIsBottom(10, XLTopBottomType.Items) : top.WhenIsTop(10, XLTopBottomType.Items)).Fill.SetBackgroundColor(XLColor.Red);
            ws.Range("D6").AddConditionalFormat().ColorScale()
                .LowestValue(XLColor.Red).Midpoint(XLCFContentType.Percent, middle, XLColor.Yellow).HighestValue(XLColor.Green);
            ws.Range("D6").AddConditionalFormat().WhenIsBlank().Fill.SetBackgroundColor(XLColor.Red);
        }

        var data = (await Run("rlq", RlqFourToSix, RlqFourToSix,
            ws => Sheet(ws, 67, false, 50), ws => Sheet(ws, 80, true, 60))).Questions!;

        Changes(data).Should().Equal("4: Answer D4>D4 CF", "5: Answer D5>D5 CF", "6: Answer D6>D6 CF");
        data.Changed.SelectMany(c => c.CellChanges).Should().OnlyContain(c => c.OldCfDisplay != c.NewCfDisplay);
        data.Changed[2].CellChanges[0].NewCfDisplay.Should().Be("colour scale (Minimum, Percent 60, Maximum); blank");
        (await RlqChanges(ws => Sheet(ws, 67, false, 50), ws => Sheet(ws, 67, false, 50))).Should().BeEmpty();
    }

    // ── Report data of unchanged questions, chapters, identical texts ─────────

    [Fact]
    public async Task UnchangedQuestion_HasItsPreviousAddresses()
    {
        void Sheet(IXLWorksheet ws, int first) => Rows(ws, first, Texts);
        var data = (await Run("rlq", RlqFourToSix, RlqFiveToSeven, ws => Sheet(ws, 4), ws => Sheet(ws, 5))).Questions!;

        data.Unchanged.Select(u => $"{u.PreviousCells![0].Address}>{u.Cells[0].Address}").Should().Equal("D4>D5", "D5>D6", "D6>D7");
    }

    [Fact]
    public async Task Clq_ChapterRowsInOneLayoutFileOnly_AreNoMoves()
    {
        var data = (await Run("clq", ClqLayout.Replace("\"chapterRows\":[3],", ""), ClqLayout, ClqSheet, ClqSheet)).Questions!;

        data.Changed.Should().BeEmpty();
        data.Renames.Should().ContainSingle().Which.NewName.Should().Be("Governance");
    }

    [Fact]
    public async Task Gd_QuestionsWithTheSameText_KeepTheirOrder()
    {
        const string text = "Please describe the measures.";
        static void Sheet(IXLWorksheet ws, params string[] texts)
        {
            ws.Cell("C3").Value = "Measures";
            for (int i = 0; i < texts.Length; i++)
            {
                ws.Cell(4 + i, 3).Value = texts[i];
                ws.Cell(4 + i, 4).Value = texts[i] == text ? $"< measure {texts.Take(i + 1).Count(t => t == text)} >" : "< other >";
            }
        }
        const string layout = """{"sheetName":"Q","answerColumns":["D"],"explanationColumn":"G","sectionRows":["3:4,5,6,7"]}""";
        const string longer = """{"sheetName":"Q","answerColumns":["D"],"explanationColumn":"G","sectionRows":["3:4,5,6,7,8"]}""";

        var data = (await Run("gd", layout, longer,
            ws => Sheet(ws, text, text, text, text), ws => Sheet(ws, "Who is the chief risk officer?", text, text, text, text))).GeneralData!;

        data.Changed.Should().BeEmpty();
        data.Unchanged.Select(u => (u.PreviousRowNumber, u.CurrentRowNumber)).Should().Equal((4, 5), (5, 6), (6, 7), (7, 8));
    }
}
