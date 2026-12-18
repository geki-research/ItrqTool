using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Presentation;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.IsaV01;

/// <summary>
/// End-to-end test of the committed ISA v01 trial workflow
/// (<c>StaticFileSource×3 → InformationSharingAgreementsValidation_v01 → FeedbackChecklistAssembler</c>)
/// through the production composition root. The trial workbooks and the trial structure file (a copy of
/// the production <c>configs/isa-v01.json</c>) are staged under the test output directory; nothing is
/// committed.
/// </summary>
public sealed class IsaV01EndToEndWorkflowTests
{
    [Fact]
    public async Task TrialWorkflow_MissingAgreement_ReportAndChecklist()
    {
        var solutionRoot = IsaV01Fixture.SolutionRoot();
        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-isav01-e2e-wf-" + Guid.NewGuid().ToString("N"));
        var dataRoot     = Path.Combine(Path.GetTempPath(), "ItrqTool-isav01-e2e-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        Directory.CreateDirectory(dataRoot);

        var workbooks = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "isa-v01");
        Directory.CreateDirectory(workbooks);
        IsaV01Fixture.Write(Path.Combine(workbooks, "isa_current_response.xlsx"), IsaV01Fixture.Kind.Current);
        IsaV01Fixture.Write(Path.Combine(workbooks, "isa_empty_template.xlsx"), IsaV01Fixture.Kind.Template);
        IsaV01Fixture.Write(Path.Combine(workbooks, "isa_previous_response.xlsx"), IsaV01Fixture.Kind.Previous,
            edit: ws => ws.Cell("D6").Clear(XLClearOptions.Contents));

        var configs = Path.Combine(AppContext.BaseDirectory, "configs");
        Directory.CreateDirectory(configs);
        await File.WriteAllTextAsync(
            Path.Combine(configs, "isa-v01-validation-trial-structure.json"), IsaV01Fixture.ProductionStructureJson());
        File.Copy(
            Path.Combine(solutionRoot, "configs", "feedback-checklist-assembler-config.json"),
            Path.Combine(configs, "feedback-checklist-assembler-config.json"), overwrite: true);
        File.Copy(
            Path.Combine(solutionRoot, "workflows", "isa-v01-validation-trial.json"),
            Path.Combine(workflowsDir, "isa-v01-validation-trial.json"));

        try
        {
            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, dataRoot);
            var sp = services.BuildServiceProvider();

            var load = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            load.Failures.Should().BeEmpty("the trial workflow JSON must load without errors");
            var workflow = load.Workflows.Single(w => w.HierarchicalPath == "isa-v01-validation-trial");
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(workflow);

            while (session.Status != WorkflowSessionStatus.Completed)
            {
                var result = await session.RunCurrentTaskAsync();
                result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
            }

            var report = ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(
                Path.Combine(session.WorkingDirectory, "isa-v01-validation-report.json")));
            report.Halted.Should().BeNull();
            report.Sheet.Should().Be(IsaV01Fixture.Sheet);
            report.TaskType.Should().Be("InformationSharingAgreementsValidation_v01");
            report.Findings.Should().ContainSingle().Which.CheckResult.Should().Contain("'Europol EC3'");

            var checklist = Path.Combine(session.WorkingDirectory, "isa-v01-feedback-checklist.xlsx");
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
