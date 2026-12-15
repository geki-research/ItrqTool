using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Presentation;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.WorksheetStructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace ItrqTool.Integration.Tests.IdentityCheck;

/// <summary>An answer of a GD question (the answer's anchor row and its compared cells).</summary>
public sealed record FixtureAnswer(int Row, string AnswerId, string Type, string? Guidance, string? Requested);

/// <summary>A question written into a fixture template. GD questions carry their answers.</summary>
public sealed record FixtureQuestion(int Row, string Id, string Number, string Wording, IReadOnlyList<FixtureAnswer>? Answers = null);

/// <summary>
/// Builds empty auditor templates laid out exactly as a SHIPPED structure file describes them (headers,
/// chapter and section names, every question row of every section filled), so the identity check tasks run
/// over them with the real reader and the real header gate. Wordings are generated from a fixed seed: every
/// question differs clearly from every other (similarity far below the 0.80 lookalike threshold).
/// </summary>
public static class IdentityTemplateFixture
{
    public static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Solution root (.slnx) not found.");
    }

    public static string StructureJson(string file) => File.ReadAllText(Path.Combine(SolutionRoot(), "configs", file));

    private static readonly string[] Vocabulary =
    [
        "access", "backup", "vendor", "patch", "incident", "change", "release", "network", "asset", "inventory",
        "policy", "audit", "review", "owner", "quarterly", "annual", "critical", "system", "service", "contract",
        "exit", "strategy", "recovery", "test", "plan", "board", "report", "risk", "appetite", "control",
        "monitoring", "logging", "event", "alert", "identity", "privileged", "account", "password", "token", "cloud",
        "provider", "data", "quality", "lineage", "model", "project", "budget", "staff", "training", "awareness",
        "physical", "site", "power", "capacity", "availability", "continuity", "crisis", "communication", "impact", "analysis",
    ];

    /// <summary>A distinct question sentence for <paramref name="seed"/>.</summary>
    public static string Wording(int seed)
    {
        var random = new Random(seed * 7919 + 17);
        var words = Enumerable.Range(0, 9).Select(_ => Vocabulary[random.Next(Vocabulary.Length)]).ToList();
        words[0] = char.ToUpperInvariant(words[0][0]) + words[0][1..];
        return $"{string.Join(' ', words)} (item {seed}).";
    }

    // ── default question sets: every row of every section ──

    public static List<FixtureQuestion> ClqQuestions(ClqStructure s, string idPrefix = "C") =>
        s.Sections!.SelectMany((sec, si) => Enumerable.Range(sec!.FirstDataRow!.Value, sec.LastDataRow!.Value - sec.FirstDataRow.Value + 1)
                .Select((row, qi) => new FixtureQuestion(row, $"{idPrefix}-{row:000}", $"{si + 1}.{qi + 1}", Wording(row))))
            .ToList();

    public static List<FixtureQuestion> RlqQuestions(RlqStructure s, string idPrefix = "R") =>
        s.Sections!.SelectMany(sec => Enumerable.Range(sec!.FirstDataRow!.Value, sec.LastDataRow!.Value - sec.FirstDataRow.Value + 1)
                .Select(row => new FixtureQuestion(row, $"{idPrefix}-{row:000}", $"{row - 3}", Wording(row))))
            .ToList();

    /// <summary>GD: one question per two rows, each with answers A-01 (first row) and A-02 (second row).</summary>
    public static List<FixtureQuestion> GdQuestions(GdStructure s)
    {
        var list = new List<FixtureQuestion>();
        foreach (var sec in s.Sections!)
            for (var row = sec.FirstDataRow; row + 1 <= sec.LastDataRow; row += 2)
                list.Add(new FixtureQuestion(row, $"G-{row:000}", $"{row}", Wording(row),
                [
                    new FixtureAnswer(row, "A-01", $"Count of {Wording(1000 + row)}", $"Guidance {Wording(2000 + row)}", $"Explain {Wording(3000 + row)}"),
                    new FixtureAnswer(row + 1, "A-02", $"Share of {Wording(4000 + row)}", null, null),
                ]));
        return list;
    }

    // ── writers ──

    private static IXLWorksheet Sheet(XLWorkbook wb, string name, WorksheetStructureSchema schema)
    {
        var ws = wb.Worksheets.Add(name);
        foreach (var col in schema.Columns)
            ws.Cell($"{col.Column}{col.Row ?? schema.HeaderRow}").Value = col.CanonicalHeader;
        return ws;
    }

    public static void WriteClq(string path, ClqStructure s, IEnumerable<FixtureQuestion> questions)
    {
        using var wb = new XLWorkbook();
        var ws = Sheet(wb, s.SheetName!, s.ToWorksheetSchema());
        var text = s.Columns!.Text!.Column!;
        foreach (var e in s.NameExpectations())
            ws.Cell($"{text}{e.Row}").Value = e.ExpectedName;
        foreach (var q in questions)
        {
            ws.Cell($"{text}{q.Row}").Value = $"{q.Number}) {q.Wording}";
            ws.Cell($"{s.Columns.XrefId!.Column}{q.Row}").Value = q.Id;
        }
        wb.SaveAs(path);
    }

    public static void WriteRlq(string path, RlqStructure s, IEnumerable<FixtureQuestion> questions)
    {
        using var wb = new XLWorkbook();
        var ws = Sheet(wb, s.SheetName!, s.ToWorksheetSchema());
        var c = s.Columns!;
        foreach (var e in s.NameExpectations())
            ws.Cell($"{c.Text!.Column}{e.Row}").Value = e.ExpectedName;
        foreach (var q in questions)
        {
            ws.Cell($"{c.QuestionNumber!.Column}{q.Row}").Value = q.Number;
            ws.Cell($"{c.Text!.Column}{q.Row}").Value = q.Wording;
            ws.Cell($"{c.XrefId!.Column}{q.Row}").Value = q.Id;
        }
        wb.SaveAs(path);
    }

    public static void WriteGd(string path, GdStructure s, IEnumerable<FixtureQuestion> questions)
    {
        using var wb = new XLWorkbook();
        var ws = Sheet(wb, s.SheetName!, s.ToWorksheetSchema());
        var c = s.Columns!;
        foreach (var sec in s.Sections!)
            ws.Cell($"{c.Text!.Column}{sec.HeaderRow}").Value = sec.ExpectedName;
        foreach (var q in questions)
        {
            ws.Cell($"{c.QuestionNumber!.Column}{q.Row}").Value = q.Number;
            ws.Cell($"{c.Text!.Column}{q.Row}").Value = q.Wording;
            foreach (var a in q.Answers ?? [])
            {
                ws.Cell($"{c.RequestedType!.Column}{a.Row}").Value = a.Type;
                if (a.Guidance is not null) ws.Cell($"{c.Guidance!.Column}{a.Row}").Value = a.Guidance;
                if (a.Requested is not null) ws.Cell($"{c.RequestedExplanation!.Column}{a.Row}").Value = a.Requested;
                ws.Cell($"{c.XrefId!.Column}{a.Row}").Value = $"{q.Id}:{a.AnswerId}";
            }
        }
        wb.SaveAs(path);
    }

    // ── running a task through the production object graph ──

    public sealed record Outcome(TaskResult Result, HtmlIdentityCheckReportData? Report);

    public static async Task<Outcome> RunAsync(
        string taskType, string currentTemplate, string previousTemplate,
        string currentStructureFile, string previousStructureFile, string workDir)
    {
        var services = new ServiceCollection();
        services.AddItrqToolServices(Path.Combine(workDir, "workflows"), Path.Combine(workDir, "data"));
        using var sp = services.BuildServiceProvider();
        var task = sp.GetServices<IWorkflowTask>().Single(t => t.TaskType == taskType);

        var reportPath = Path.Combine(workDir, "report.html");
        var ctx = new TaskExecutionContext("identity-check",
            new Dictionary<string, string> { ["currentTemplate"] = currentTemplate, ["previousTemplate"] = previousTemplate },
            new Dictionary<string, string> { ["report"] = reportPath },
            NullLogger.Instance, workDir)
        {
            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["currentStructureFullFilename"] = Path.Combine(SolutionRoot(), "configs", currentStructureFile),
                ["previousStructureFullFilename"] = Path.Combine(SolutionRoot(), "configs", previousStructureFile),
            },
        };
        var result = await task.ExecuteAsync(ctx, CancellationToken.None);
        return new Outcome(result, File.Exists(reportPath) ? ReadReport(reportPath) : null);
    }

    /// <summary>The report data embedded in a written report page.</summary>
    public static HtmlIdentityCheckReportData ReadReport(string reportPath)
    {
        var html = File.ReadAllText(reportPath);
        var json = Regex.Match(html, @"const REPORT_DATA = (.*?);\r?\n", RegexOptions.Singleline).Groups[1].Value;
        return JsonSerializer.Deserialize<HtmlIdentityCheckReportData>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>The flagged entries as (level, question id, id, kind), in report order.</summary>
    public static IReadOnlyList<(string Level, string? QuestionId, string Id, string Kind)> Flagged(HtmlIdentityCheckReportData r) =>
        r.Entries.Where(e => e.Flagged).Select(e => (e.Level, e.QuestionId, e.Current.Id, e.Kind)).ToList();
}
