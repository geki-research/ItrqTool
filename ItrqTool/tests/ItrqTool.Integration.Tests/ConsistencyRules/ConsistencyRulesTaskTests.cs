using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Integration.Tests.GdV02PrevV01;
using ItrqTool.Integration.Tests.RlqV01;
using ItrqTool.Integration.Tests.RlqV02;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Tasks;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.ConsistencyRules;

/// <summary>
/// The optional consistency rules (<c>consistencyRulesFullFilename</c>) through all five GD and RLQ validation
/// tasks: real reader, real structure gate, clean baseline trios. Every case names three numeric answers of
/// the current response A &lt; B &lt; C with their cells. The rules themselves are covered by the unit tests
/// (ConsistencyExpressionTests, ConsistencyRuleListTests, ConsistencyRuleCheckTests).
/// </summary>
public sealed class ConsistencyRulesTaskTests
{
    private const string GdV01        = "GeneralDataValidation_v01";
    private const string GdV02PrevV01 = "GeneralDataValidation_v02_prev_v01";
    private const string RlqV01       = "RiskLevelQuestionValidation_v01";
    private const string RlqV02       = "RiskLevelQuestionValidation_v02";
    private const string RlqV02PrevV01 = "RiskLevelQuestionValidation_v02_prev_v01";

    public static TheoryData<string> Tasks => [GdV01, GdV02PrevV01, RlqV01, RlqV02, RlqV02PrevV01];

    private sealed record Answer(string Id, string Cell);

    // The fixture answers: GD Q1 = 1, Q2:A-01 = 2, Q2:A-02 = 3; RLQ x1 = 1, x2 = 2, x4 = 4.
    private static (Answer A, Answer B, Answer C) Answers(string task) => IsGd(task)
        ? (new("Q1", "H4"), new("Q2:A-01", "H11"), new("Q2:A-02", "H12"))
        : (new("x1", "H6"), new("x2", "H7"), new("x4", "H13"));

    private static bool IsGd(string task) => task.StartsWith("GeneralData", StringComparison.Ordinal);

    private static string CurrentVersion(string task) => task is GdV01 or RlqV01 ? "v01" : "v02";

    private static string XrefColumn(string task) => CurrentVersion(task) == "v01" ? "Q" : "R";

    private static string RulesJson(string task, params string[] rules) => $$"""
        { "questionnaire": "{{(IsGd(task) ? "gd" : "rlq")}}", "version": "{{CurrentVersion(task)}}",
          "rules": [ {{string.Join(", ", rules)}} ] }
        """;

    private static IWorkflowTask MakeTask(string task)
    {
        var reader = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
        var gate = StructureGateTestSupport.Strategies;
        return task switch
        {
            GdV01         => new GeneralDataValidationV01Task(reader, gate, NullLogger<GeneralDataValidationV01Task>.Instance),
            GdV02PrevV01  => new GeneralDataValidationV02PrevV01Task(reader, gate, NullLogger<GeneralDataValidationV02PrevV01Task>.Instance),
            RlqV01        => new RiskLevelQuestionValidationV01Task(reader, gate, NullLogger<RiskLevelQuestionValidationV01Task>.Instance),
            RlqV02        => new RiskLevelQuestionValidationV02Task(reader, gate, NullLogger<RiskLevelQuestionValidationV02Task>.Instance),
            RlqV02PrevV01 => new RiskLevelQuestionValidationV02PrevV01Task(reader, gate, NullLogger<RiskLevelQuestionValidationV02PrevV01Task>.Instance),
            _ => throw new ArgumentOutOfRangeException(nameof(task), task, null),
        };
    }

    private sealed record Outcome(TaskResult Result, string? ReportJson)
    {
        public string Messages => string.Join(" | ", Result.Messages.Select(m => m.Text));

        public ValidationReport Report
        {
            get
            {
                Result.Succeeded.Should().BeTrue(Messages);
                return ValidationReportSerializer.Deserialize(ReportJson!);
            }
        }
    }

    // rulesJson null = no parameter.
    private static async Task<Outcome> Run(
        string task, string? rulesJson, Action<IXLWorksheet>? editCurrent = null, Action<IXLWorksheet>? editTemplate = null,
        string? severityOverrides = null, string? rulesPath = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-consistency-rules", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string File_(string name) => Path.Combine(dir, name);
            var (current, template, previous) = (File_("current.xlsx"), File_("template.xlsx"), File_("previous.xlsx"));
            string currentStructure, previousStructure;
            switch (task)
            {
                case GdV01:
                    GdV01BaselineFactory.WriteCurrent(current);
                    GdV01BaselineFactory.WriteTemplate(template);
                    GdV01BaselineFactory.WritePrevious(previous);
                    currentStructure = previousStructure = GdV01BaselineFactory.SyntheticStructureJson;
                    break;
                case GdV02PrevV01:
                    GdV02PrevV01BaselineFactory.WriteCurrent(current);
                    GdV02PrevV01BaselineFactory.WriteTemplate(template);
                    GdV02PrevV01BaselineFactory.WritePrevious(previous);
                    currentStructure  = GdV02PrevV01BaselineFactory.SyntheticCurrentStructureJson;
                    previousStructure = GdV02PrevV01BaselineFactory.SyntheticPreviousStructureJson;
                    break;
                case RlqV01:
                    RlqV01BaselineFactory.WriteCurrent(current);
                    RlqV01BaselineFactory.WriteTemplate(template);
                    RlqV01BaselineFactory.WritePrevious(previous);
                    currentStructure = previousStructure = RlqV01BaselineFactory.SyntheticStructureJson;
                    break;
                default:
                    RlqV02BaselineFactory.WriteCurrent(current);
                    RlqV02BaselineFactory.WriteTemplate(template);
                    currentStructure = RlqV02BaselineFactory.SyntheticStructureJson;
                    if (task == RlqV02) RlqV02BaselineFactory.WritePrevious(previous);
                    else                RlqV01BaselineFactory.WritePrevious(previous);
                    previousStructure = task == RlqV02 ? currentStructure : RlqV01BaselineFactory.SyntheticStructureJson;
                    break;
            }
            Edit(current, editCurrent);
            Edit(template, editTemplate);
            await File.WriteAllTextAsync(File_("current.json"), currentStructure);
            await File.WriteAllTextAsync(File_("previous.json"), previousStructure);

            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["currentStructureFullFilename"]  = File_("current.json"),
                ["previousStructureFullFilename"] = File_("previous.json"),
                ["deviationThreshold"]            = "0.25",
            };
            if (CurrentVersion(task) == "v02")
                parameters["materialChangeExplanationTriggers"] = "Yes";
            if (severityOverrides is not null)
                parameters["severityOverrides"] = severityOverrides;
            if (rulesJson is not null)
            {
                await File.WriteAllTextAsync(File_("rules.json"), rulesJson);
                parameters["consistencyRulesFullFilename"] = File_("rules.json");
            }
            if (rulesPath is not null)
                parameters["consistencyRulesFullFilename"] = rulesPath;

            return await Execute(task, dir, current, template, previous, parameters);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static async Task<Outcome> Execute(
        string task, string dir, string current, string template, string previous, Dictionary<string, string> parameters)
    {
        var report = Path.Combine(dir, "report.json");
        var result = await MakeTask(task).ExecuteAsync(new TaskExecutionContext(
            "validate",
            new Dictionary<string, string>
            {
                ["currentResponse"] = current, ["emptyTemplate"] = template, ["previousResponse"] = previous,
            },
            new Dictionary<string, string> { ["report"] = report }, NullLogger.Instance, dir)
        {
            Parameters = parameters,
        }, CancellationToken.None);
        return new Outcome(result, File.Exists(report) ? await File.ReadAllTextAsync(report) : null);
    }

    private static void Edit(string path, Action<IXLWorksheet>? edit)
    {
        if (edit is null) return;
        using var wb = new XLWorkbook(path);
        edit(wb.Worksheets.First());
        wb.Save();
    }

    private static string Rule(string left, string relation, string right, string extra = "") =>
        $$"""{ "left": "{{left}}", "relation": "{{relation}}", "right": "{{right}}"{{extra}} }""";

    // ── findings ──

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task RulesThatAreMet_LeaveTheReportExactlyAsWithoutRules(string task)
    {
        var (a, b, c) = Answers(task);

        var with = await Run(task, RulesJson(task,
            Rule($"[{b.Id}]", ">=", $"[{a.Id}]"), Rule($"[{c.Id}]", ">=", $"[{a.Id}] + [{b.Id}]"),
            Rule($"[{a.Id}]", "!=", $"[{b.Id}]"), Rule($"[{a.Id}]", "bothZeroOrNeither", $"[{b.Id}]")));
        var without = await Run(task, rulesJson: null);

        with.Report.Findings.Should().BeEmpty(with.ReportJson);
        with.ReportJson.Should().Be(without.ReportJson);
    }

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task ViolatedRule_IsTheOnlyFinding_WithEveryField(string task)
    {
        var (a, b, c) = Answers(task);

        var outcome = await Run(task, RulesJson(task,
            Rule($"[{a.Id}]", ">=", $"[{b.Id}] + [{c.Id}]", """, "severity": "Warning", "reason": "B and C are parts of A.", "comment": "INTERNAL" """)));

        var third = IsGd(task) ? 3 : 4;
        outcome.Report.Findings.Should().ContainSingle().Which.Should().Be(new ValidationFinding(
            ValidationCheck.SanityCheck, FindingEvaluation.Warning,
            CellAddresses:  $"{a.Cell}; {b.Cell}; {c.Cell}",
            QuestionNumber: IsGd(task) ? "1; 2" : "x1; x2; x4",
            QuestionText:   "Relation between several answers (see check result)",
            RequestedData:  "N/A",
            ProvidedBy:     "TestOU",
            CheckResult:    $"{a.Cell} (1) must be greater than or equal to {b.Cell} (2) + {c.Cell} ({third}) = {2 + third}. " +
                            "Reason: B and C are parts of A."));
        outcome.ReportJson.Should().NotContain("INTERNAL");
    }

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task ChangedCurrentAnswer_IsWhatTheRuleSees(string task)
    {
        // C becomes 0: the rule compares the current response, not last year's (which still has 3 or 4).
        var (a, _, c) = Answers(task);

        var outcome = await Run(task, RulesJson(task, Rule($"[{a.Id}]", "bothZeroOrNeither", $"[{c.Id}]")),
            editCurrent: ws => ws.Cell(c.Cell).Value = 0);

        outcome.Report.Findings.Where(f => f.Check == ValidationCheck.SanityCheck).Should().ContainSingle()
            .Which.CheckResult.Should().Be(
                $"{a.Cell} (1) and {c.Cell} (0) must either both be 0 or both be different from 0.");
    }

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task BlankAnswer_IsOnlyReportedAsMissing(string task)
    {
        var (a, b, _) = Answers(task);

        var outcome = await Run(task, RulesJson(task, Rule($"[{a.Id}]", ">=", $"[{b.Id}]")),
            editCurrent: ws => ws.Cell(b.Cell).Value = "");

        outcome.Report.Findings.Should().ContainSingle()
            .Which.Check.Should().Be(ValidationCheck.MissingResponse);
    }

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task SeverityOverride_WorksOnlyWithARulesFile(string task)
    {
        const string Override = "sanity.consistency-rule.violated=Information";
        var (a, b, _) = Answers(task);

        var with = await Run(task, RulesJson(task, Rule($"[{a.Id}]", ">=", $"[{b.Id}]")), severityOverrides: Override);
        var without = await Run(task, rulesJson: null, severityOverrides: Override);

        with.Report.Findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Information);
        without.Result.Succeeded.Should().BeFalse("the finding does not exist without rules");
        without.Messages.Should().Contain("sanity.consistency-rule.violated");
    }

    // ── a file that cannot be used fails the task ──

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task IdNotInTheTemplateOrNotNumeric_FailsTheTask(string task)
    {
        var (a, b, c) = Answers(task);

        var outcome = await Run(task, RulesJson(task, Rule($"[{a.Id}] + [NOPE-1]", ">=", $"[{b.Id}] + [{c.Id}]")),
            editTemplate: ws => ws.Cell(c.Cell).CreateDataValidation().List("\"1,2\"", true));

        outcome.Result.Succeeded.Should().BeFalse();
        outcome.ReportJson.Should().BeNull();
        outcome.Messages.Should().Contain("Consistency rules file error (").And.Contain(
            $"not in the empty template: NOPE-1; not a numeric answer (WholeNumber or Decimal) in the empty template: {c.Id}.");
    }

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task UnusableTemplateIds_AreReportedInsteadOfTheRules(string task)
    {
        // Without its id, A is unknown to the template; the Fatal about the blank id says why.
        var (a, b, _) = Answers(task);

        var outcome = await Run(task, RulesJson(task, Rule($"[{a.Id}]", ">=", $"[{b.Id}]")),
            editTemplate: ws => ws.Cell($"{XrefColumn(task)}{a.Cell[1..]}").Value = "");

        outcome.Report.Halted.Should().BeTrue();
        outcome.Report.Findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Fatal);
    }

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task FileOfAnotherVersion_FailsTheTask(string task)
    {
        var (a, b, _) = Answers(task);
        var version = CurrentVersion(task);
        var other = version == "v01" ? "v02" : "v01";

        var outcome = await Run(task,
            RulesJson(task, Rule($"[{a.Id}]", ">=", $"[{b.Id}]")).Replace($"\"{version}\"", $"\"{other}\""));

        outcome.Result.Succeeded.Should().BeFalse();
        outcome.Messages.Should().Contain("Consistency rules file error (")
            .And.Contain($"version must be '{version}' to match the structure file (found '{other}').");
    }

    [Theory]
    [MemberData(nameof(Tasks))]
    public async Task MissingFile_FailsTheTask(string task)
    {
        var outcome = await Run(task, rulesJson: null, rulesPath: @"C:\does-not-exist\rules.json");

        outcome.Result.Succeeded.Should().BeFalse();
        outcome.Messages.Should().Contain(@"consistencyRulesFullFilename: C:\does-not-exist\rules.json");
    }

    // ── the shipped rule files on the auditor template (a v01-layout workbook) ──

    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Solution root (.slnx) not found above test output directory.");
    }

    private static async Task<Outcome> RunShippedRules(string questionnaire, params (string Cell, int Value)[] answers)
    {
        var root = SolutionRoot();
        var template = Path.Combine(root, "templates", "ITRQ_RefYear2025_CustomFormat_Template.xlsx");
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-consistency-rules-template", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var current = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook(template))
            {
                var ws = wb.Worksheet(questionnaire == "gd" ? "General Data" : "IT Risk Level Questions");
                foreach (var (cell, value) in answers)
                    ws.Cell(cell).Value = value;
                wb.SaveAs(current);
            }
            return await Execute(questionnaire == "gd" ? GdV01 : RlqV01, dir, current, template, template,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["currentStructureFullFilename"]  = Path.Combine(root, "configs", $"{questionnaire}-v01.json"),
                    ["previousStructureFullFilename"] = Path.Combine(root, "configs", $"{questionnaire}-v01.json"),
                    ["deviationThreshold"]            = "0.25",
                    ["consistencyRulesFullFilename"]  = Path.Combine(root, "configs", $"{questionnaire}-v01-consistency-rules.json"),
                });
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // Succeeding proves every id of the file exists and is numeric in the template.
    [Fact]
    public async Task ShippedRlqRules_TheAuditorTemplate_RemediationActions()
    {
        var outcome = await RunShippedRules("rlq", ("H19", 5), ("H20", 7));

        var finding = outcome.Report.Findings.Where(f => f.Check == ValidationCheck.SanityCheck).Should().ContainSingle().Subject;
        finding.CellAddresses.Should().Be("H19; H20");
        finding.QuestionNumber.Should().Be("8; 8a");
        finding.Evaluation.Should().Be(FindingEvaluation.Error);
        finding.CheckResult.Should().Be("H19 (5) must be greater than or equal to H20 (7). Reason: 8a is part of 8.");
    }

    [Fact]
    public async Task ShippedGdRules_TheAuditorTemplate_TotalAndForecast()
    {
        var outcome = await RunShippedRules("gd",
            ("H62", 100), ("H63", 60), ("H64", 30),      // total = intra + extra group: Error
            ("H47", 10), ("H48", 5), ("H53", 20));       // forecast >= security budget: Warning

        outcome.Report.Findings.Where(f => f.Check == ValidationCheck.SanityCheck)
            .Select(f => (f.CellAddresses, f.Evaluation)).Should().BeEquivalentTo(
            [
                ("H62; H63; H64", FindingEvaluation.Error),
                ("H47; H48; H53", FindingEvaluation.Warning),
            ]);
    }

    [Theory]
    [InlineData("gd")]
    [InlineData("rlq")]
    public void ShippedV02Rules_AreTheV01Rules(string questionnaire)
    {
        string Text(string version) => File.ReadAllText(
            Path.Combine(SolutionRoot(), "configs", $"{questionnaire}-{version}-consistency-rules.json"));

        Text("v02").Should().Be(Text("v01").Replace("\"version\": \"v01\"", "\"version\": \"v02\""));
    }
}
