using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Integration.Tests.RlqV01;
using ItrqTool.Integration.Tests.RlqV02;
using ItrqTool.Presentation;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.RlqV02PrevV01;

/// <summary>
/// Runs the committed trial workflow <c>rlq-v02-prev-v01-validation-trial.json</c> (StaticFileSource×3 →
/// RiskLevelQuestionValidation_v02_prev_v01 → FeedbackChecklistAssembler) through the production composition
/// root, with a v02 current response and template and a v01 previous response.
/// </summary>
public sealed class RlqV02PrevV01EndToEndWorkflowTests
{
    private const string Name = "rlq-v02-prev-v01";

    private static DirectoryInfo SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir ?? throw new InvalidOperationException("Solution root (.slnx) not found above test output directory.");
    }

    // consistencyRules: the content of a rules file, named by the optional parameter of the validate node.
    private static async Task<(ValidationReport Report, List<(string Cells, string Evaluation)> Checklist)> RunTrial(
        Action<IXLWorksheet>? editPrevious = null, string? consistencyRules = null, List<string[]>? checklistRows = null)
    {
        var root      = SolutionRoot().FullName;
        var workbooks = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", Name);
        var configs   = Path.Combine(AppContext.BaseDirectory, "configs");
        Directory.CreateDirectory(workbooks);
        Directory.CreateDirectory(configs);
        RlqV02BaselineFactory.WriteCurrent(Path.Combine(workbooks, "rlq_current_response.xlsx"));
        RlqV02BaselineFactory.WriteTemplate(Path.Combine(workbooks, "rlq_empty_template.xlsx"));
        var previousPath = Path.Combine(workbooks, "rlq_previous_response.xlsx");
        RlqV01BaselineFactory.WritePrevious(previousPath);
        if (editPrevious is not null)
        {
            using var wb = new XLWorkbook(previousPath);
            editPrevious(wb.Worksheets.First());
            wb.Save();
        }
        await File.WriteAllTextAsync(
            Path.Combine(configs, $"{Name}-validation-trial-current-structure.json"), RlqV02BaselineFactory.SyntheticStructureJson);
        await File.WriteAllTextAsync(
            Path.Combine(configs, $"{Name}-validation-trial-previous-structure.json"), RlqV01BaselineFactory.SyntheticStructureJson);
        File.Copy(Path.Combine(root, "configs", "feedback-checklist-assembler-config.json"),
            Path.Combine(configs, "feedback-checklist-assembler-config.json"), overwrite: true);

        var temp         = Path.Combine(Path.GetTempPath(), "ItrqTool-rlqv02prevv01-e2e", Guid.NewGuid().ToString("N"));
        var workflowsDir = Directory.CreateDirectory(Path.Combine(temp, "wf")).FullName;
        var dataRoot     = Directory.CreateDirectory(Path.Combine(temp, "data")).FullName;
        try
        {
            var workflow = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "workflows", $"{Name}-validation-trial.json")))!;
            if (consistencyRules is not null)
            {
                var rulesPath = Path.Combine(temp, "rules.json");
                await File.WriteAllTextAsync(rulesPath, consistencyRules);
                workflow["tasks"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == "validate")!
                    ["parameters"]!["consistencyRulesFullFilename"] = rulesPath;
            }
            await File.WriteAllTextAsync(Path.Combine(workflowsDir, "trial.json"), workflow.ToJsonString());
            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, dataRoot);
            using var sp = services.BuildServiceProvider();
            var loaded = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            loaded.Failures.Should().BeEmpty();
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(loaded.Workflows.Single());

            while (session.Status != WorkflowSessionStatus.Completed)
            {
                var result = await session.RunCurrentTaskAsync();
                result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
            }

            var report = ValidationReportSerializer.Deserialize(
                await File.ReadAllTextAsync(Path.Combine(session.WorkingDirectory, $"{Name}-validation-report.json")));
            using var checklist = new XLWorkbook(Path.Combine(session.WorkingDirectory, $"{Name}-feedback-checklist.xlsx"));
            var rows = checklist.Worksheet("Checklist").RowsUsed().Skip(1)
                .Select(r => (r.Cell("D").GetString(), r.Cell("H").GetString())).ToList();
            checklistRows?.AddRange(checklist.Worksheet("Checklist").RowsUsed().Skip(1)
                .Select(r => "BCDEFGHI".Select(c => r.Cell($"{c}").GetString()).ToArray()));
            return (report, rows);
        }
        finally { try { Directory.Delete(temp, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task TrialWorkflow_CleanTrio_EmptyReportAndChecklist()
    {
        var (report, _) = await RunTrial();   // reads the checklist workbook, so it must exist

        report.TaskType.Should().Be("RiskLevelQuestionValidation_v02_prev_v01");
        report.Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task TrialWorkflow_ChangedAnswer_ReachesTheChecklist()
    {
        var (report, checklist) = await RunTrial(ws => ws.Cell(13, "H").Value = 100);

        GdV01Assert.Exactly(report.Findings,
            new GdV01ExpectedFinding(ValidationCheck.Deviation, FindingEvaluation.Information, "H13", "(100)"));
        checklist.Should().Contain(("H13", "Information"));
    }

    [Fact]
    public async Task TrialWorkflow_ViolatedConsistencyRule_ReachesTheChecklistWithAllItsCells()
    {
        var rows = new List<string[]>();
        await RunTrial(checklistRows: rows, consistencyRules: """
            { "questionnaire": "rlq", "version": "v02", "rules": [
              { "left": "[x1]", "relation": ">=", "right": "[x2]", "reason": "x2 is part of x1.", "comment": "INTERNAL" } ] }
            """);

        // Worksheet, question number, cells, question text, requested data, provided by, evaluation, check result.
        rows.Should().ContainSingle().Which.Should().Equal(
            "IT Risk Level Questions", "x1; x2", "H6; H7", "Relation between several answers (see check result)",
            "N/A", "TestOU", "Error",
            "H6 (1) must be greater than or equal to H7 (2). Reason: x2 is part of x1.");
    }
}
