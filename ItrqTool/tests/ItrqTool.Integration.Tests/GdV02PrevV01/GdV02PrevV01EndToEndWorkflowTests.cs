using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Presentation;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.GdV02PrevV01;

/// <summary>
/// End-to-end tests for the GD v02 (previous v01) validation trial workflow. Drives
/// <c>StaticFileSource×3 → GeneralDataValidation_v02_prev_v01 → FeedbackChecklistAssembler</c>
/// through the production composition root with a v02 current response, a v02 empty template and a
/// v01 previous response, and asserts report content, checklist wiring, and halt propagation.
/// </summary>
public sealed class GdV02PrevV01EndToEndWorkflowTests
{
    private const string WorkflowFile = "gd-v02-prev-v01-validation-trial.json";
    private const string ReportFile   = "gd-v02-prev-v01-validation-report.json";
    private const string ChecklistFile = "gd-v02-prev-v01-feedback-checklist.xlsx";

    private static string WorkbooksDir =>
        Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "gd-v02-prev-v01");

    private static string CurrentPath  => Path.Combine(WorkbooksDir, "gd_current_response.xlsx");
    private static string TemplatePath => Path.Combine(WorkbooksDir, "gd_empty_template.xlsx");
    private static string PreviousPath => Path.Combine(WorkbooksDir, "gd_previous_response.xlsx");

    private static DirectoryInfo FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }

    private static (string workflowsDir, string workflowDataRoot) MakeTempDirs()
    {
        var wf   = Path.Combine(Path.GetTempPath(), "ItrqTool-gdv02prevv01-e2e-wf-"   + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(Path.GetTempPath(), "ItrqTool-gdv02prevv01-e2e-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(wf);
        Directory.CreateDirectory(data);
        return (wf, data);
    }

    private static async Task Stage(DirectoryInfo solutionRoot)
    {
        Directory.CreateDirectory(WorkbooksDir);
        GdV02PrevV01BaselineFactory.WriteCurrent(CurrentPath);
        GdV02PrevV01BaselineFactory.WriteTemplate(TemplatePath);
        GdV02PrevV01BaselineFactory.WritePrevious(PreviousPath);

        var configsOut = Path.Combine(AppContext.BaseDirectory, "configs");
        Directory.CreateDirectory(configsOut);
        await File.WriteAllTextAsync(
            Path.Combine(configsOut, "gd-v02-prev-v01-validation-trial-current-config.json"),
            GdV02PrevV01BaselineFactory.SyntheticCurrentConfigJson);
        await File.WriteAllTextAsync(
            Path.Combine(configsOut, "gd-v02-prev-v01-validation-trial-previous-config.json"),
            GdV02PrevV01BaselineFactory.SyntheticPreviousConfigJson);
        File.Copy(
            Path.Combine(solutionRoot.FullName, "configs", "feedback-checklist-assembler-config.json"),
            Path.Combine(configsOut, "feedback-checklist-assembler-config.json"), overwrite: true);
    }

    private static void Edit(string path, Action<IXLWorksheet> edit)
    {
        using var wb = new XLWorkbook(path);
        edit(wb.Worksheet(GdV02PrevV01BaselineFactory.SheetName));
        wb.Save();
    }

    private static WorkflowSession BuildSession(DirectoryInfo solutionRoot, string workflowsDir, string workflowDataRoot)
    {
        File.Copy(
            Path.Combine(solutionRoot.FullName, "workflows", WorkflowFile),
            Path.Combine(workflowsDir, WorkflowFile));

        var services = new ServiceCollection();
        services.AddItrqToolServices(workflowsDir, workflowDataRoot);
        var sp = services.BuildServiceProvider();

        var loadResult = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
        loadResult.Failures.Should().BeEmpty("the trial workflow JSON must load without errors");
        var workflow = loadResult.Workflows.Single(w => w.HierarchicalPath == "gd-v02-prev-v01-validation-trial");

        return sp.GetRequiredService<WorkflowSessionFactory>().Create(workflow);
    }

    private static async Task AdvanceToCompleted(WorkflowSession session)
    {
        while (session.Status != WorkflowSessionStatus.Completed)
        {
            var result = await session.RunCurrentTaskAsync();
            result.Succeeded.Should().BeTrue(
                "task must succeed; messages: {0}", string.Join("; ", result.Messages.Select(m => m.Text)));
        }
    }

    private static async Task<ValidationReport> RunTrial(Action? mutate = null, Action<WorkflowSession>? inspect = null)
    {
        var solutionRoot = FindSolutionRoot();
        var (workflowsDir, workflowDataRoot) = MakeTempDirs();
        await Stage(solutionRoot);
        mutate?.Invoke();
        try
        {
            var session = BuildSession(solutionRoot, workflowsDir, workflowDataRoot);
            await AdvanceToCompleted(session);
            var report = ValidationReportSerializer.Deserialize(
                await File.ReadAllTextAsync(Path.Combine(session.WorkingDirectory, ReportFile)));
            inspect?.Invoke(session);
            return report;
        }
        finally
        {
            try { Directory.Delete(workflowsDir,     recursive: true); } catch (IOException) { }
            try { Directory.Delete(workflowDataRoot, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task TrialWorkflow_BaselineZero_ReportEmptyAndChecklistExists()
    {
        var solutionRoot = FindSolutionRoot();
        var report = await RunTrial(inspect: session =>
        {
            var checklistPath = Path.Combine(session.WorkingDirectory, ChecklistFile);
            new FileInfo(checklistPath).Length.Should().BeGreaterThan(1024, "the checklist must be a real workbook");

            var trialOutputDir = Path.Combine(solutionRoot.FullName, "trial-output", "gd-v02-prev-v01");
            Directory.CreateDirectory(trialOutputDir);
            File.Copy(CurrentPath,  Path.Combine(trialOutputDir, "gd_current_response.xlsx"),  overwrite: true);
            File.Copy(TemplatePath, Path.Combine(trialOutputDir, "gd_empty_template.xlsx"),    overwrite: true);
            File.Copy(PreviousPath, Path.Combine(trialOutputDir, "gd_previous_response.xlsx"), overwrite: true);
            File.Copy(checklistPath, Path.Combine(trialOutputDir, ChecklistFile), overwrite: true);
        });

        report.Findings.Should().BeEmpty("the clean mixed-version trio must yield zero findings");
        report.Halted.Should().BeNull();
        report.Sheet.Should().Be("General Data");
        report.TaskType.Should().Be("GeneralDataValidation_v02_prev_v01");
    }

    [Fact]
    public async Task TrialWorkflow_SeededMissingHowExplanation_ExactSetAndChecklistRow()
    {
        var report = await RunTrial(
            mutate: () => Edit(CurrentPath, ws => ws.Cell(11, "M").Value = ""),
            inspect: session =>
            {
                using var checklist = new XLWorkbook(Path.Combine(session.WorkingDirectory, ChecklistFile));
                var rows = checklist.Worksheet("Checklist").RowsUsed().Skip(1).ToList();
                rows.Should().Contain(r => r.Cell("D").GetString() == "M11" && r.Cell("H").GetString() == "Error",
                    "the Rule 1 finding must reach the checklist (CellAddresses D, Evaluation H)");
                rows.Should().Contain(r => r.Cell("G").GetString() == "TestOU",
                    "provided-by (v02 column P) must reach the checklist");
            });

        GdV01Assert.Exactly(report.Findings,
            new GdV01ExpectedFinding(ValidationCheck.ConditionalRequirement, FindingEvaluation.Error,
                "M11", "L11 is 'Yes'"));
    }

    [Fact]
    public async Task TrialWorkflow_BlankXrefIdInCurrent_ReportHaltedWithFatalAtR4()
    {
        var report = await RunTrial(mutate: () => Edit(CurrentPath, ws => ws.Cell(4, "R").Value = ""));

        report.Halted.Should().BeTrue();
        GdV01Assert.Exactly(report.Findings,
            new GdV01ExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Fatal, "R4", "blank"));
    }

    [Fact]
    public async Task TrialWorkflow_HeaderDriftInV01PreviousOnly_TaskSucceedsAndReportHalted()
    {
        var report = await RunTrial(mutate: () => Edit(PreviousPath, ws => ws.Cell(10, "D").Value = "G-ST (old)"));

        report.Halted.Should().BeTrue();
        GdV01Assert.Exactly(report.Findings,
            new GdV01ExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Fatal,
                "D10", "the previous response"));
    }

    [Fact]
    public async Task TrialWorkflow_V02FileGivenAsPrevious_StructureGateReportsUnexpectedStructure()
    {
        // A v02 workbook in the previous slot: the structure gate (gd/v01 expected) reports it, and the
        // v01 parser then finds no xrefs in Q, so the identity gate halts as well. Surfaced, not silent.
        var report = await RunTrial(mutate: () => GdV02PrevV01BaselineFactory.WriteCurrent(PreviousPath));

        report.Findings.Should().Contain(f =>
            f.Check == ValidationCheck.Structure && f.Evaluation == FindingEvaluation.Fatal &&
            f.CheckResult.StartsWith("structure.unexpected-worksheet-structure", StringComparison.Ordinal) &&
            f.CheckResult.Contains("gd-v01", StringComparison.Ordinal));
        report.Halted.Should().BeTrue();
    }
}
