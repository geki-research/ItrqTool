using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.Tests.IdentityCheck;

// Task-level tests of the three identity check tasks over a mocked reader: parameters, files, structure
// files, the header gate (continues), the chapter/section name check (stops), outcomes in the report and
// cancellation. The structure files are the shipped ones; the workbook files only need to exist.
public sealed class IdentityCheckTaskTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-identity-task-tests", Guid.NewGuid().ToString("N"));

    public IdentityCheckTaskTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Solution root (.slnx) not found.");
    }

    private static string Shipped(string name) => File.ReadAllText(Path.Combine(SolutionRoot(), "configs", name));

    private const string Backup = "Backups of critical systems are tested at least once a year.";
    private const string Access = "Privileged access rights are reviewed every quarter by the owner.";
    private const string Vendor = "Each outsourcing contract names an exit strategy and a fallback.";

    // ── fixtures ──

    private sealed class Strategy(WorksheetStructureResult? result = null) : ISchemaVerificationStrategy
    {
        public List<(string FilePath, WorksheetStructureSchema Schema)> Calls { get; } = [];
        public int SchemaFormatVersion => 1;
        public WorksheetStructureResult Verify(WorksheetStructureSchema schema,
            IReadOnlyDictionary<string, ExcelCellStructure> headerCells, string filePath)
        {
            Calls.Add((filePath, schema));
            return result ?? WorksheetStructureResult.Match();
        }
    }

    private static ExcelRowStructure Row(int row, params (string Column, string Text)[] cells) =>
        new(row, cells.ToDictionary(c => c.Column, c => new ExcelCellStructure(c.Text, null, null, null)));

    // Chapter and section names of a CLQ structure, plus questions (row → id, wording).
    private static IReadOnlyList<ExcelRowStructure> ClqRows(string structureJson, string xrefColumn,
        IEnumerable<(int Row, string Id, string Wording)> questions, string? renameRow5 = null)
    {
        var s = ClqStructureLoader.Load(structureJson);
        var rows = s.NameExpectations().Select(e => Row(e.Row, ("D", e.Row == 5 && renameRow5 is not null ? renameRow5 : e.ExpectedName)))
            .Concat(questions.Select((q, i) => Row(q.Row, ("D", $"1.{i + 1}) {q.Wording}"), (xrefColumn, q.Id))))
            .OrderBy(r => r.RowNumber)
            .ToList();
        return rows;
    }

    private sealed record Run(TaskResult Result, HtmlIdentityCheckReportData? Report, Strategy Strategy);

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private async Task<Run> RunAsync(
        Func<IExcelStructureReader, ISchemaVerificationStrategy, IHtmlIdentityCheckReportWriter, IWorkflowTask> create,
        string currentStructure, string previousStructure,
        IReadOnlyList<ExcelRowStructure> currentRows, IReadOnlyList<ExcelRowStructure> previousRows,
        Dictionary<string, string>? extraParameters = null, Strategy? strategy = null, CancellationToken ct = default,
        bool omitParameters = false)
    {
        var current = WriteFile("current.xlsx", "x");
        var previous = WriteFile("previous.xlsx", "x");
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadRows(current, Arg.Any<string>()).Returns(currentRows);
        reader.ReadRows(previous, Arg.Any<string>()).Returns(previousRows);
        reader.ReadCells(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>())
            .Returns(new Dictionary<string, ExcelCellStructure>());

        HtmlIdentityCheckReportData? report = null;
        var writer = Substitute.For<IHtmlIdentityCheckReportWriter>();
        writer.When(w => w.WriteReport(Arg.Any<HtmlIdentityCheckReportData>(), Arg.Any<string>()))
            .Do(c => report = c.Arg<HtmlIdentityCheckReportData>());

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!omitParameters)
        {
            parameters["currentStructureFullFilename"] = WriteFile("current-structure.json", currentStructure);
            parameters["previousStructureFullFilename"] = WriteFile("previous-structure.json", previousStructure);
        }
        foreach (var (k, v) in extraParameters ?? []) parameters[k] = v;

        strategy ??= new Strategy();
        var task = create(reader, strategy, writer);
        var ctx = new TaskExecutionContext("identity", new Dictionary<string, string>
            {
                ["currentTemplate"] = current, ["previousTemplate"] = previous,
            },
            new Dictionary<string, string> { ["report"] = Path.Combine(_dir, "report.html") },
            NullLogger.Instance, _dir) { Parameters = parameters };
        var result = await task.ExecuteAsync(ctx, ct);
        return new Run(result, report, strategy);
    }

    private static IWorkflowTask Clq(IExcelStructureReader r, ISchemaVerificationStrategy s, IHtmlIdentityCheckReportWriter w) =>
        new ControlLevelQuestionIdentityCheckTask(r, [s], w, NullLogger<ControlLevelQuestionIdentityCheckTask>.Instance);

    private static IWorkflowTask Rlq(IExcelStructureReader r, ISchemaVerificationStrategy s, IHtmlIdentityCheckReportWriter w) =>
        new RiskLevelQuestionIdentityCheckTask(r, [s], w, NullLogger<RiskLevelQuestionIdentityCheckTask>.Instance);

    private static IWorkflowTask Gd(IExcelStructureReader r, ISchemaVerificationStrategy s, IHtmlIdentityCheckReportWriter w) =>
        new GeneralDataIdentityCheckTask(r, [s], w, NullLogger<GeneralDataIdentityCheckTask>.Instance);

    // CLQ: current v01 (xref N), previous v02 (xref O) — the shipped version pair.
    private Task<Run> ClqRunAsync(
        IEnumerable<(int, string, string)> current, IEnumerable<(int, string, string)> previous,
        Dictionary<string, string>? parameters = null, Strategy? strategy = null, string? renameCurrentRow5 = null,
        CancellationToken ct = default) =>
        RunAsync(Clq, Shipped("clq-v01.json"), Shipped("clq-v02.json"),
            ClqRows(Shipped("clq-v01.json"), "N", current, renameCurrentRow5),
            ClqRows(Shipped("clq-v02.json"), "O", previous), parameters, strategy, ct);

    // ── tests ──

    [Fact]
    public void TaskTypes_AreTheWorkflowTypeStrings()
    {
        var reader = Substitute.For<IExcelStructureReader>();
        var writer = Substitute.For<IHtmlIdentityCheckReportWriter>();
        Clq(reader, new Strategy(), writer).TaskType.Should().Be("ControlLevelQuestionIdentityCheck");
        Rlq(reader, new Strategy(), writer).TaskType.Should().Be("RiskLevelQuestionIdentityCheck");
        Gd(reader, new Strategy(), writer).TaskType.Should().Be("GeneralDataIdentityCheck");
    }

    [Fact]
    public async Task Clq_ReportsEveryOutcome_AndChecksEachYearAgainstItsOwnFile()
    {
        var run = await ClqRunAsync(
            current:  [(6, "C-1", Backup), (7, "C-2", Access + " Annually."), (8, "C-3b", Vendor), (9, "C-9", "A brand new question about cloud exits.")],
            previous: [(6, "C-1", Backup), (7, "C-2", Access), (8, "C-3", Vendor)]);

        run.Result.Succeeded.Should().BeTrue();
        run.Report!.Entries.Select(e => (e.Current.Id, e.Kind)).Should().Equal(
            ("C-3b", "new-id-lookalike"), ("C-2", "wording-changed"), ("C-9", "new-id"), ("C-1", "unchanged"));
        run.Report.Retired.Should().ContainSingle().Which.ClaimedBy.Should().Equal("C-3b");
        run.Report.CurrentStructure.Should().Be("clq v01");
        run.Report.PreviousStructure.Should().Be("clq v02");
        run.Report.Entries.Single(e => e.Current.Id == "C-2").Current.Number.Should().Be("1.2");
        run.Report.Entries.Single(e => e.Current.Id == "C-1").Current.Section
            .Should().Be("ICT Governance and ICT Risk Management / ICT and digital operational resilience strategy");
        run.Strategy.Calls.Select(c => (Path.GetFileName(c.FilePath), c.Schema.QuestionnaireVersion))
            .Should().Equal(("current.xlsx", "v01"), ("previous.xlsx", "v02"));
        run.Result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Warning
            && m.Text.StartsWith("2 id(s) to review: 0 conflict(s), 1 new id(s) with known wording, 1 wording change(s)"));
    }

    [Fact]
    public async Task Clq_NothingChanged_GivesAnInfoSummary()
    {
        var questions = new[] { (6, "C-1", Backup), (7, "C-2", Access) };

        var run = await ClqRunAsync(questions, questions);

        run.Report!.Entries.Should().OnlyContain(e => e.Kind == "unchanged");
        run.Result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Info && m.Text.StartsWith("0 id(s) to review"));
    }

    [Fact]
    public async Task HeaderMismatch_IsReported_AndTheComparisonStillRuns()
    {
        var mismatch = WorksheetStructureResult.Mismatch([new ValidationFinding(ValidationCheck.Structure,
            FindingEvaluation.Fatal, "D2", null, null, null, null, "structure.unexpected-worksheet-structure: D2 differs")]);

        var run = await ClqRunAsync([(6, "C-1", Backup)], [(6, "C-1", Backup)], strategy: new Strategy(mismatch));

        run.Result.Succeeded.Should().BeTrue();
        run.Report!.Halted.Should().BeFalse();
        run.Report.StructureProblems.Should().Equal(
            "This year: structure.unexpected-worksheet-structure: D2 differs",
            "Last year: structure.unexpected-worksheet-structure: D2 differs");
        run.Report.Entries.Should().ContainSingle();
        run.Result.Messages.Count(m => m.Severity == MessageSeverity.Error).Should().Be(2);
    }

    [Fact]
    public async Task SectionNameMismatch_StopsTheComparison()
    {
        var run = await ClqRunAsync([(6, "C-1", Backup)], [(6, "C-1", Access)], renameCurrentRow5: "Strategy (renamed)");

        run.Result.Succeeded.Should().BeTrue();
        run.Report!.Halted.Should().BeTrue();
        run.Report.Entries.Should().BeEmpty();
        run.Report.StructureProblems.Should().Equal(
            "This year: the section name at D5 is 'Strategy (renamed)'; the structure file expects 'ICT and digital operational resilience strategy'.");
        run.Result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error && m.Text.StartsWith("Comparison stopped"));
    }

    [Fact]
    public async Task LookalikeThreshold_AndReportTitle_AreApplied()
    {
        var run = await ClqRunAsync([(6, "N", "abcdefghXY")], [(6, "P", "abcdefghij")],
            new() { ["lookalikeThreshold"] = "0.81", ["reportTitle"] = "My title" });

        run.Report!.Title.Should().Be("My title");
        run.Report.LookalikeThreshold.Should().Be(0.81);
        run.Report.Entries.Single().Kind.Should().Be("new-id");
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("0,8")]
    [InlineData("abc")]
    public async Task InvalidThreshold_Fails(string value)
    {
        var run = await ClqRunAsync([(6, "C-1", Backup)], [(6, "C-1", Backup)], new() { ["lookalikeThreshold"] = value });

        run.Result.Succeeded.Should().BeFalse();
        run.Result.Messages.Single().Text.Should().Contain("lookalikeThreshold");
        run.Report.Should().BeNull();
    }

    [Fact]
    public async Task MissingParameters_Fail()
    {
        var run = await RunAsync(Clq, "", "", [], [], omitParameters: true);

        run.Result.Succeeded.Should().BeFalse();
        run.Result.Messages.Single().Text.Should().Be(
            "Required parameter(s) missing or empty: currentStructureFullFilename, previousStructureFullFilename.");
    }

    [Fact]
    public async Task MissingStructureFile_Fails()
    {
        var run = await RunAsync(Clq, "", "", [], [], new() { ["currentStructureFullFilename"] = Path.Combine(_dir, "nope.json") });

        run.Result.Succeeded.Should().BeFalse();
        run.Result.Messages.Single().Text.Should().StartWith("File(s) not found: currentStructureFullFilename:");
    }

    [Fact]
    public async Task InvalidStructureFile_Fails_NamingTheFile()
    {
        var run = await RunAsync(Clq, Shipped("rlq-v01.json"), Shipped("clq-v02.json"), [], []);

        run.Result.Succeeded.Should().BeFalse();
        run.Result.Messages.Single().Text.Should().Contain("current-structure.json").And.Contain("questionnaire must be 'clq'");
    }

    [Fact]
    public async Task TemplateWithoutIds_Fails()
    {
        var run = await ClqRunAsync([(6, "C-1", Backup)], []);

        run.Result.Succeeded.Should().BeFalse();
        run.Result.Messages.Last().Text.Should().StartWith("No question with an id was found in last year's template");
    }

    [Fact]
    public async Task Cancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => ClqRunAsync([(6, "C-1", Backup)], [(6, "C-1", Backup)], ct: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // ── RLQ ──

    private static IReadOnlyList<ExcelRowStructure> RlqRows(string structureJson, string xrefColumn,
        IEnumerable<(int Row, string Id, string Wording)> questions)
    {
        var s = RlqStructureLoader.Load(structureJson);
        return s.NameExpectations().Select(e => Row(e.Row, ("D", e.ExpectedName)))
            .Concat(questions.Select((q, i) => Row(q.Row, ("C", $"{i + 1}"), ("D", q.Wording), (xrefColumn, q.Id))))
            .OrderBy(r => r.RowNumber).ToList();
    }

    [Theory]
    [InlineData("rlq-v02.json", "R", "rlq-v01.json", "Q")]
    [InlineData("rlq-ed-v02.json", "V", "rlq-ed-v01.json", "U")]
    public async Task Rlq_SwappedIds_AreConflicts(string currentFile, string currentXref, string previousFile, string previousXref)
    {
        var run = await RunAsync(Rlq, Shipped(currentFile), Shipped(previousFile),
            RlqRows(Shipped(currentFile), currentXref, [(4, "R-1", Access), (5, "R-2", Backup), (6, "R-3", Vendor)]),
            RlqRows(Shipped(previousFile), previousXref, [(4, "R-1", Backup), (5, "R-2", Access), (6, "R-3", Vendor)]));

        run.Result.Succeeded.Should().BeTrue();
        run.Report!.Entries.Select(e => (e.Current.Id, e.Kind)).Should().Equal(
            ("R-1", "conflict"), ("R-2", "conflict"), ("R-3", "unchanged"));
        run.Report.Entries[0].Notes.Should().Contain(n => n.StartsWith("Swapped"));
        run.Report.Entries[0].Current.Number.Should().Be("1");
    }

    [Fact]
    public async Task Rlq_ContiguousRowsOfOneId_AreOneQuestion_AndADuplicateIdIsUnusable()
    {
        var current = RlqRows(Shipped("rlq-v01.json"), "Q", [(4, "R-1", Backup), (6, "R-2", Access), (7, "R-1", Vendor)])
            .Append(Row(5, ("Q", "R-1"))).OrderBy(r => r.RowNumber).ToList();   // row 5 continues R-1
        var previous = RlqRows(Shipped("rlq-v01.json"), "Q", [(4, "R-1", Backup), (6, "R-2", Access)]);

        var run = await RunAsync(Rlq, Shipped("rlq-v01.json"), Shipped("rlq-v01.json"), current, previous);

        run.Report!.Unusable.Select(u => (u.Template, u.Row, u.Id, u.Reason)).Should().Equal(
            ("this year", 4, "R-1", "id used more than once"), ("this year", 7, "R-1", "id used more than once"));
        run.Report.Entries.Select(e => (e.Current.Id, e.Kind)).Should().Equal(("R-2", "unchanged"));
    }

    // ── GD ──

    private static IReadOnlyList<ExcelRowStructure> GdRows(string structureJson, string xrefColumn,
        params (int Row, string Xref, string? Number, string? Text, string? Guidance, string Type, string? Requested)[] rows)
    {
        var s = ItrqTool.Tasks.GeneralData.GdStructureLoader.Load(structureJson, structureJson.Contains("\"v02\"") ? "v02" : "v01");
        return s.Sections!.Select(sec => Row(sec.HeaderRow, ("D", sec.ExpectedName)))
            .Concat(rows.Select(r => Row(r.Row, new[]
                {
                    ("C", r.Number), ("D", r.Text), ("E", r.Guidance), ("F", (string?)r.Type), ("I", r.Requested), (xrefColumn, (string?)r.Xref),
                }.Where(c => c.Item2 is not null).Select(c => (c.Item1, c.Item2!)).ToArray())))
            .OrderBy(r => r.RowNumber).ToList();
    }

    private const string StaffText = "Number of IT personnel within the 1st line of defence (LoD)";
    private const string Ftes = "# of IT 1st LoD FTEs: integer (whole number) greater than or equal to 0.";
    private const string Vacancies = "# of IT 1st LoD staff vacancies: integer (whole number) greater than or equal to 0.";
    private const string Turnover = "% of IT 1st LoD staff turnover: decimal number between 0 and 100 (inclusive).";
    private const string Months = "Average period (# of months) position remained vacant: integer greater than or equal to 0.";

    [Fact]
    public async Task Gd_SharedQuestionText_SwappedQuestionIds_AreConflicts()
    {
        // Two question ids share one display text (rows 11-14, one number); only their answers differ.
        (int, string, string?, string?, string?, string, string?)[] Sheet(string first, string second) =>
        [
            (11, $"{first}:A-01", "7", StaffText, "Please indicate the FTEs.", Ftes, "Which functions?"),
            (12, $"{first}:A-02", null, null, "No guideline.", Vacancies, null),
            (13, $"{second}:A-01", null, null, "Turnover definition.", Turnover, "Please elaborate."),
            (14, $"{second}:A-02", null, null, "No guideline.", Months, null),
        ];

        var run = await RunAsync(Gd, Shipped("gd-v02.json"), Shipped("gd-v01.json"),
            GdRows(Shipped("gd-v02.json"), "R", Sheet("G-ST-07-02", "G-ST-07-01")),
            GdRows(Shipped("gd-v01.json"), "Q", Sheet("G-ST-07-01", "G-ST-07-02")));

        run.Result.Succeeded.Should().BeTrue();
        run.Report!.Entries.Where(e => e.Level == "question").Select(e => (e.Current.Id, e.Kind, e.Notes.Any(n => n.StartsWith("Swapped"))))
            .Should().Equal(("G-ST-07-02", "conflict", true), ("G-ST-07-01", "conflict", true));
        run.Report.Entries.Should().OnlyContain(e => e.Level == "question");   // answers of a conflict are skipped
        run.Report.Entries[0].Current.Detail.Should().Be($"Requested types of the answers: A-01: {Ftes} | A-02: {Vacancies}");
        run.Report.Entries[0].Candidates.Single().Detail.Should().Be($"Requested types of the answers: A-01: {Ftes} | A-02: {Vacancies}");
    }

    [Fact]
    public async Task Gd_AnswerIds_AreCheckedWithinEachQuestion_IncludingInheritedGuidance()
    {
        var previous = GdRows(Shipped("gd-v01.json"), "Q",
            (11, "G-ST-07-01:A-01", "7", StaffText, "Please indicate the FTEs.", Ftes, "Which functions?"),
            (12, "G-ST-07-01:A-02", null, null, null, Vacancies, null));
        var current = GdRows(Shipped("gd-v01.json"), "Q",
            (11, "G-ST-07-01:A-02", "7", StaffText, "Please indicate the FTEs.", Ftes, "Which functions?"),
            (12, "G-ST-07-01:A-01", null, null, null, Vacancies, null));

        var run = await RunAsync(Gd, Shipped("gd-v01.json"), Shipped("gd-v01.json"), current, previous);

        // The question's answers kept their types but swapped ids: the question-level compared text is the
        // same, so the question is unchanged, and the answers are two swapped conflicts.
        run.Report!.Entries.Select(e => (e.Level, e.QuestionId, e.Current.Id, e.Kind)).Should().Equal(
            ("answer", "G-ST-07-01", "A-02", "conflict"),
            ("answer", "G-ST-07-01", "A-01", "conflict"),
            ("question", (string?)null, "G-ST-07-01", "unchanged"));
        run.Report.Entries[1].Current.Wording.Should().Be(
            $"Requested type: {Vacancies}\nGuidance: Please indicate the FTEs.\nRequested explanations: —");
    }

    [Fact]
    public async Task Gd_UnknownVersion_Fails()
    {
        var run = await RunAsync(Gd, Shipped("gd-v02.json").Replace("\"v02\"", "\"v03\""), Shipped("gd-v01.json"), [], []);

        run.Result.Succeeded.Should().BeFalse();
        run.Result.Messages.Single().Text.Should().Contain("version must be one of 'v01', 'v02' (found 'v03')");
    }
}
