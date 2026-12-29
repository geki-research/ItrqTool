using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV01;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// RLQ and GD: every text of the auditor is compared with the empty template, and the template decides whether an
/// explanation is requested (user decisions 2026-12-28).
/// </summary>
public sealed class AuditorTextTests
{
    private const string Request = "Please specify the systems.";

    private static Task<ValidationReport> Run(string stack, Action<IXLWorksheet> current, Action<IXLWorksheet>? template = null) =>
        stack.Split(' ') switch
        {
            ["rlq", var v] => Rlq(v, current, template),
            ["gd", var v]  => Gd(v, current, template),
            _ => throw new ArgumentOutOfRangeException(nameof(stack)),
        };

    private static GdV01ExpectedFinding Altered(string cell, string name, string expected, string actual) =>
        new(ValidationCheck.FrozenValue, FindingEvaluation.Warning, cell,
            $"Frozen reference text differs from the template in: {name}." +
            $"\nExpected (template): {Shown(expected)}\nActual (response): {Shown(actual)}");

    // Whitespace in a quoted text is shown as a glyph; the notes in brackets are not texts.
    private static string Shown(string text) => text.StartsWith('(') ? text : text.Replace(' ', '·');

    private static GdV01ExpectedFinding Incomplete(string cell) =>
        new(ValidationCheck.MissingResponse, FindingEvaluation.Error, cell, "An explanation was requested but");

    public static TheoryData<string, string, string> Cells()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var (stack, row) in new[] { ("rlq v01", 6), ("rlq v02", 6), ("rlq v02_prev_v01", 7), ("gd v01", 11), ("gd v02", 11) })
            foreach (var (column, name) in new[] { ("C", "question number"), ("E", "guidance"), ("F", "requested format") })
                data.Add(stack, $"{column}{row}", name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cells))]
    public async Task ChangedAuditorText_IsReportedWithBothTexts(string stack, string cell, string name)
    {
        var report = await Run(stack, ws => ws.Cell(cell).Value = "changed", ws => ws.Cell(cell).Value = "original");

        GdV01Assert.Exactly(report.Findings, Altered(cell, name, "original", "changed"));
    }

    // GD carries a question's number down from the row above; the emptied cell itself is what counts.
    [Theory]
    [MemberData(nameof(Cells))]
    public async Task EmptiedAuditorText_IsReported_AndTheQuestionIsNamedByTheTemplate(string stack, string cell, string name)
    {
        var report = await Run(stack, ws => ws.Cell(cell).Clear(XLClearOptions.Contents), ws => ws.Cell(cell).Value = "original");

        GdV01Assert.Exactly(report.Findings, Altered(cell, name, "original", "(empty)"));
        if (name == "question number") report.Findings[0].QuestionNumber.Should().Be("original");
    }

    [Theory]
    [InlineData("rlq v01", 9)]   // a further row of question x3
    [InlineData("rlq v02", 9)]
    [InlineData("rlq v02_prev_v01", 6)]
    [InlineData("gd v01", 11)]
    [InlineData("gd v02", 11)]
    public async Task ClearedRequest_IsReported_AndTheExplanationIsStillRequired(string stack, int row)
    {
        var report = await Run(stack,
            ws => { ws.Cell($"I{row}").Clear(XLClearOptions.Contents); ws.Cell($"K{row}").Clear(XLClearOptions.Contents); },
            ws => ws.Cell($"I{row}").Value = Request);

        GdV01Assert.Exactly(report.Findings,
            Altered($"I{row}", "requested explanation", Request, "(empty)"), Incomplete($"K{row}"));
        report.Findings.Single(f => f.Check == ValidationCheck.MissingResponse).RequestedData.Should().EndWith(Request);
    }

    [Theory]
    [InlineData("rlq v01", 9)]
    [InlineData("gd v01", 11)]
    public async Task RequestTypedByTheUnit_IsAChangedTextOnly(string stack, int row)
    {
        var report = await Run(stack,
            ws => { ws.Cell($"I{row}").Value = "own"; ws.Cell($"K{row}").Clear(XLClearOptions.Contents); },
            ws => ws.Cell($"I{row}").Clear(XLClearOptions.Contents));

        GdV01Assert.Exactly(report.Findings, Altered($"I{row}", "requested explanation", "(empty)", "own"));
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task Rlq_LastRowOfAQuestionMissing_ItsRequestIsReported(string version)
    {
        var report = await Rlq(version, ws => ws.Row(10).Clear(XLClearOptions.Contents), ws => ws.Cell("I10").Value = Request);

        GdV01Assert.Exactly(report.Findings,
            Altered("I10", "requested explanation", Request, "(row missing; template row 10)"));
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task Gd_ExplanationRowsArePairedByTheirFullId(string version)
    {
        var xref = version == V01 ? "Q" : "R";
        Action<IXLWorksheet> Rows(string id11, string id12, string request12) => ws =>
        {
            ws.Cell($"{xref}11").Value = $"Q2:A-01:{id11}";
            ws.Cell($"{xref}12").Value = $"Q2:A-01:{id12}";
            ws.Range("C12:L12").Clear(XLClearOptions.Contents);
            ws.Cell("I12").Value = request12;
            ws.Cell("K12").Value = "explained";
        };

        (await Gd(version, Rows("E-01", "E-02", Request), Rows("E-01", "E-02", Request), Rows("E-01", "E-02", Request)))
            .Findings.Should().BeEmpty();

        var renamed = await Gd(version, Rows("E-01", "E-03", Request), Rows("E-01", "E-02", Request), Rows("E-01", "E-02", Request));
        GdV01Assert.Exactly(renamed.Findings,
            Altered("I12", "requested explanation", Request, "(row missing; template row 12)"),
            Altered("I12", "requested explanation", "(no such row)", Request));
    }

    // The parts of an id are compared trimmed, so a space after the colon is still the same row.
    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task Gd_SpaceWithinTheId_IsTheSameRow(string version)
    {
        void Spaced(IXLWorksheet ws) => ws.Cell(version == V01 ? "Q11" : "R11").Value = "Q2: A-01";

        (await Gd(version, Spaced)).Findings.Should().BeEmpty();

        var report = await Gd(version,
            ws => { Spaced(ws); ws.Cell("I11").Clear(XLClearOptions.Contents); ws.Cell("K11").Clear(XLClearOptions.Contents); },
            ws => ws.Cell("I11").Value = Request);
        GdV01Assert.Exactly(report.Findings,
            Altered("I11", "requested explanation", Request, "(empty)"), Incomplete("K11"));
    }

    // An answer only one workbook has is reported as such, not once more per text.
    [Fact]
    public async Task Gd_MissingAnswer_ItsTextsAreNotReported()
    {
        var report = await Gd(V01, ws => ws.Row(12).Clear(XLClearOptions.Contents), lastRow: 12);

        report.Findings.Should().ContainSingle(Dump(report.Findings)).Which.CheckResult.Should().Contain("Q2:A-02");
    }
}
