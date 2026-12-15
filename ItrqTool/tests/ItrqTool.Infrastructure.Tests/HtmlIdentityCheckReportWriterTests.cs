using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Reporting;
using ItrqTool.Infrastructure.Reporting;

namespace ItrqTool.Infrastructure.Tests;

public sealed class HtmlIdentityCheckReportWriterTests
{
    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-identity-report-tests", Guid.NewGuid().ToString("N"));

    private static HtmlIdentityCheckReportData Empty() => new(
        Title: "Control Level Questions Identity Check",
        Questionnaire: "Control Level Questions",
        CurrentWorkbookPath: @"C:\cur\template-2026.xlsx",
        PreviousWorkbookPath: @"C:\prev\template-2025.xlsx",
        CurrentStructure: "clq v01",
        PreviousStructure: "clq v02",
        LookalikeThreshold: 0.8,
        GeneratedAt: new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero),
        StructureProblems: [],
        Halted: false,
        Entries: [],
        Retired: [],
        Unusable: []);

    private static HtmlIdentityItem Item(string id, string wording) => new(id, 7, "1.2", "Section", wording);

    private static string Write(HtmlIdentityCheckReportData data)
    {
        var dir = TestWorkDir();
        var path = Path.Combine(dir, "nested", "report.html");
        try
        {
            new HtmlIdentityCheckReportWriter().WriteReport(data, path);
            return File.ReadAllText(path);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static string EmbeddedJson(string html) =>
        Regex.Match(html, @"const REPORT_DATA = (.*?);\r?\n", RegexOptions.Singleline).Groups[1].Value;

    [Fact]
    public void EmptyReport_CreatesTheDirectory_AndNamesBothWorkbooksAndTheThreshold()
    {
        var html = Write(Empty());

        html.Should().StartWith("<!DOCTYPE html>");
        html.Should().Contain("<title>Control Level Questions Identity Check</title>");
        html.Should().Contain("This year: template-2026.xlsx (clq v01)");
        html.Should().Contain("Last year: template-2025.xlsx (clq v02)");
        html.Should().Contain("Lookalike threshold: 0.80");
    }

    [Fact]
    public void Entries_AreEmbedded_WithTheirKindsAndWordings()
    {
        var entry = new HtmlIdentityEntry("question", null, "conflict", true,
            Item("C-1", "New wording") with { Detail = "Requested types of the answers: A-01: count" }, Item("C-1", "Old wording"), 0.2,
            [Item("C-9", "New wording")], 1.0, null, null,
            "The id now carries the wording of C-9.", ["Swapped with C-9"]);

        var html = Write(Empty() with { Entries = [entry] });

        var json = EmbeddedJson(html);
        json.Should().Contain("\"kind\":\"conflict\"");
        json.Should().Contain("\"wording\":\"Old wording\"");
        json.Should().Contain("Swapped with C-9");
        json.Should().Contain("\"detail\":\"Requested types of the answers: A-01: count\"");
    }

    [Fact]
    public void ScriptAndMarkup_InWordings_CannotBreakOutOfTheEmbeddedJson()
    {
        var evil = "</script><script>alert(1)</script> & \"quotes\"";
        var entry = new HtmlIdentityEntry("question", null, "wording-changed", true,
            Item("X", evil), Item("X", "old"), 0.1, [], null, null, null, evil, []);

        var html = Write(Empty() with { Entries = [entry], Title = "<b>T</b>" });

        html.Should().NotContain("<script>alert(1)");
        html.Should().Contain("<title>&lt;b&gt;T&lt;/b&gt;</title>");
        Regex.Matches(html, "</script>").Count.Should().Be(1);
    }

    [Fact]
    public void StructureProblems_AndRetiredAndUnusableIds_AreEmbedded()
    {
        var data = Empty() with
        {
            StructureProblems = ["Section header D5 is 'X'; expected 'Y'."],
            Halted = true,
            Retired = [new HtmlIdentityRetired("answer", "G-1", Item("A-02", "Type"), ["A-03"])],
            Unusable = [new HtmlIdentityUnusable("question", null, "last year", 9, "Q9", "duplicated")],
        };

        var json = EmbeddedJson(Write(data));

        json.Should().Contain("\"halted\":true");
        json.Should().Contain("expected \\u0027Y\\u0027");
        json.Should().Contain("\"claimedBy\":[\"A-03\"]");
        json.Should().Contain("\"reason\":\"duplicated\"");
    }
}
