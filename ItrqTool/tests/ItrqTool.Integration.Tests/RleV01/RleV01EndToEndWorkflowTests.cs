using System.IO;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Presentation;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.RleV01;

/// <summary>
/// End-to-end test of the committed RLE v01 trial workflow
/// (<c>StaticFileSource×3 → RiskLevelExposureValidation_v01 → FeedbackChecklistAssembler</c>) through the
/// production composition root. The trial workbooks and the trial structure file (a copy of the
/// production <c>configs/rle-v01.json</c>) are staged under the test output directory; nothing is
/// committed.
/// </summary>
public sealed class RleV01EndToEndWorkflowTests
{
    [Fact]
    public async Task TrialWorkflow_CleanTrio_EmptyReportAndChecklist()
    {
        var solutionRoot = RleV01Fixture.SolutionRoot();
        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-rlev01-e2e-wf-" + Guid.NewGuid().ToString("N"));
        var dataRoot     = Path.Combine(Path.GetTempPath(), "ItrqTool-rlev01-e2e-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        Directory.CreateDirectory(dataRoot);

        var workbooks = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "rle-v01");
        Directory.CreateDirectory(workbooks);
        RleV01Fixture.Write(Path.Combine(workbooks, "rle_current_response.xlsx"), RleV01Fixture.Kind.Current);
        RleV01Fixture.Write(Path.Combine(workbooks, "rle_empty_template.xlsx"),   RleV01Fixture.Kind.Template);
        RleV01Fixture.Write(Path.Combine(workbooks, "rle_previous_response.xlsx"), RleV01Fixture.Kind.Previous);

        var configs = Path.Combine(AppContext.BaseDirectory, "configs");
        Directory.CreateDirectory(configs);
        await File.WriteAllTextAsync(
            Path.Combine(configs, "rle-v01-validation-trial-structure.json"), RleV01Fixture.ProductionStructureJson());
        File.Copy(
            Path.Combine(solutionRoot, "configs", "feedback-checklist-assembler-config.json"),
            Path.Combine(configs, "feedback-checklist-assembler-config.json"), overwrite: true);
        File.Copy(
            Path.Combine(solutionRoot, "workflows", "rle-v01-validation-trial.json"),
            Path.Combine(workflowsDir, "rle-v01-validation-trial.json"));

        try
        {
            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, dataRoot);
            var sp = services.BuildServiceProvider();

            var load = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            load.Failures.Should().BeEmpty("the trial workflow JSON must load without errors");
            var workflow = load.Workflows.Single(w => w.HierarchicalPath == "rle-v01-validation-trial");
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(workflow);

            while (session.Status != WorkflowSessionStatus.Completed)
            {
                var result = await session.RunCurrentTaskAsync();
                result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
            }

            var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(
                Path.Combine(session.WorkingDirectory, "rle-v01-validation-report.json")));
            report.Findings.Should().BeEmpty("the clean trial trio yields no findings");
            report.Halted.Should().BeNull();
            report.Sheet.Should().Be(RleV01Fixture.Sheet);
            report.TaskType.Should().Be("RiskLevelExposureValidation_v01");

            var checklist = Path.Combine(session.WorkingDirectory, "rle-v01-feedback-checklist.xlsx");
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
