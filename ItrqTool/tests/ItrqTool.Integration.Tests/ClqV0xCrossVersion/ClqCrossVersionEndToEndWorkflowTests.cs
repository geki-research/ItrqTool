using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Presentation;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.ClqV0xCrossVersion;

/// <summary>
/// Runs the committed trial workflows <c>clq-v02-prev-v01-validation-trial.json</c> and
/// <c>clq-v01-prev-v02-validation-trial.json</c> (StaticFileSource×3 → validate → FeedbackChecklistAssembler)
/// through the production composition root.
/// </summary>
public sealed class ClqCrossVersionEndToEndWorkflowTests
{
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task TrialWorkflow_ChangedAnswer_ReachesTheChecklist(string version)
    {
        var name      = $"clq-{version}-prev-{ClqCrossVersionFixture.Other(version)}";
        var root      = ClqTaskParameters.SolutionRoot();
        var workbooks = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", name);
        var configs   = Path.Combine(AppContext.BaseDirectory, "configs");
        Directory.CreateDirectory(workbooks);
        Directory.CreateDirectory(configs);
        new ClqCrossVersionFixture(version, workbooks).Write().SetPreviousAnswer("4", 6);
        foreach (var file in new[] { "clq-v01.json", "clq-v02.json", "feedback-checklist-assembler-config.json" })
            File.Copy(Path.Combine(root, "configs", file), Path.Combine(configs, file), overwrite: true);

        var temp         = Path.Combine(Path.GetTempPath(), "ItrqTool-clq-cross-version-e2e", Guid.NewGuid().ToString("N"));
        var workflowsDir = Directory.CreateDirectory(Path.Combine(temp, "wf")).FullName;
        var dataRoot     = Directory.CreateDirectory(Path.Combine(temp, "data")).FullName;
        try
        {
            File.Copy(Path.Combine(root, "workflows", $"{name}-validation-trial.json"),
                Path.Combine(workflowsDir, $"{name}-validation-trial.json"));
            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, dataRoot);
            using var sp = services.BuildServiceProvider();
            var loaded = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            loaded.Failures.Should().BeEmpty();
            var workflow = loaded.Workflows.Single();
            workflow.HierarchicalPath.Should().Be($"{name}-validation-trial");
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(workflow);

            while (session.Status != WorkflowSessionStatus.Completed)
            {
                var result = await session.RunCurrentTaskAsync();
                result.Succeeded.Should().BeTrue(string.Join("; ", result.Messages.Select(m => m.Text)));
            }

            var report = ValidationReportSerializer.Deserialize(
                await File.ReadAllTextAsync(Path.Combine(session.WorkingDirectory, $"{name}-validation-report.json")));
            report.TaskType.Should().Be($"ControlLevelQuestionValidation_{name["clq-".Length..].Replace('-', '_')}");
            GdV01Assert.Exactly(report.Findings,
                new GdV01ExpectedFinding(ValidationCheck.Deviation, FindingEvaluation.Information, "H6", "4 → 2"));

            using var checklist = new XLWorkbook(Path.Combine(session.WorkingDirectory, $"{name}-feedback-checklist.xlsx"));
            checklist.Worksheet("Checklist").RowsUsed().Skip(1)
                .Select(r => (r.Cell("D").GetString(), r.Cell("H").GetString()))
                .Should().Equal(("H6", "Information"));
        }
        finally { try { Directory.Delete(temp, recursive: true); } catch (IOException) { } }
    }
}
