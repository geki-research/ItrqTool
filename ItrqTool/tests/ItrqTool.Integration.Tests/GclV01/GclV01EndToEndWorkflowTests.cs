using System.IO;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Presentation;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.GclV01;

/// <summary>
/// End-to-end test of the committed GCL v01 trial workflow
/// (<c>StaticFileSource×2 → GrossCostsLossesValidation_v01 → FeedbackChecklistAssembler</c>) through the
/// production composition root. The trial workbooks and the trial structure file (a copy of the
/// production <c>configs/gcl-v01.json</c>) are staged under the test output directory; nothing is
/// committed.
/// </summary>
public sealed class GclV01EndToEndWorkflowTests
{
    [Fact]
    public async Task TrialWorkflow_SumMismatch_ReportAndChecklist()
    {
        var solutionRoot = GclV01Fixture.SolutionRoot();
        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv01-e2e-wf-" + Guid.NewGuid().ToString("N"));
        var dataRoot     = Path.Combine(Path.GetTempPath(), "ItrqTool-gclv01-e2e-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        Directory.CreateDirectory(dataRoot);

        var workbooks = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "gcl-v01");
        Directory.CreateDirectory(workbooks);
        GclV01Fixture.Write(Path.Combine(workbooks, "gcl_current_response.xlsx"), GclV01Fixture.Kind.Current,
            edit: ws => ws.Cell("E7").Value = 160);
        GclV01Fixture.Write(Path.Combine(workbooks, "gcl_empty_template.xlsx"), GclV01Fixture.Kind.Template);

        var configs = Path.Combine(AppContext.BaseDirectory, "configs");
        Directory.CreateDirectory(configs);
        await File.WriteAllTextAsync(
            Path.Combine(configs, "gcl-v01-validation-trial-structure.json"), GclV01Fixture.ProductionStructureJson());
        File.Copy(
            Path.Combine(solutionRoot, "configs", "feedback-checklist-assembler-config.json"),
            Path.Combine(configs, "feedback-checklist-assembler-config.json"), overwrite: true);
        File.Copy(
            Path.Combine(solutionRoot, "workflows", "gcl-v01-validation-trial.json"),
            Path.Combine(workflowsDir, "gcl-v01-validation-trial.json"));

        try
        {
            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, dataRoot);
            var sp = services.BuildServiceProvider();

            var load = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            load.Failures.Should().BeEmpty("the trial workflow JSON must load without errors");
            var workflow = load.Workflows.Single(w => w.HierarchicalPath == "gcl-v01-validation-trial");
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(workflow);

            while (session.Status != WorkflowSessionStatus.Completed)
            {
                var result = await session.RunCurrentTaskAsync();
                result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
            }

            var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(
                Path.Combine(session.WorkingDirectory, "gcl-v01-validation-report.json")));
            report.Halted.Should().BeNull();
            report.Sheet.Should().Be(GclV01Fixture.Sheet);
            report.TaskType.Should().Be("GrossCostsLossesValidation_v01");
            report.Findings.Should().ContainSingle().Which.CellAddresses.Should().Be("E7");

            var checklist = Path.Combine(session.WorkingDirectory, "gcl-v01-feedback-checklist.xlsx");
            File.Exists(checklist).Should().BeTrue("FeedbackChecklistAssembler must produce the checklist");
            new FileInfo(checklist).Length.Should().BeGreaterThan(1024);
        }
        finally
        {
            try { Directory.Delete(workflowsDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(dataRoot, recursive: true); } catch (IOException) { }
        }
    }
}
