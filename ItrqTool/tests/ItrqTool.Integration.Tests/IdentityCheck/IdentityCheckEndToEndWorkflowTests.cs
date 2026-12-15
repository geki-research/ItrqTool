using System.IO;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Presentation;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireStructure;
using static ItrqTool.Integration.Tests.IdentityCheck.IdentityTemplateFixture;

namespace ItrqTool.Integration.Tests.IdentityCheck;

/// <summary>
/// End-to-end runs of the committed identity check trial workflows
/// (<c>StaticFileSource×2 → …IdentityCheck</c>) through the production composition root. The trial
/// workbooks are staged under the test output directory (one renumbered id each); nothing is committed.
/// The workflows name the shipped structure files.
/// </summary>
public sealed class IdentityCheckEndToEndWorkflowTests
{
    public static TheoryData<string> Questionnaires => new() { "clq", "rlq", "gd" };

    [Theory]
    [MemberData(nameof(Questionnaires))]
    public async Task TrialWorkflow_RenumberedId_IsTheOnlyFinding(string q)
    {
        var solutionRoot = SolutionRoot();
        var workflowsDir = Path.Combine(Path.GetTempPath(), $"ItrqTool-{q}-identity-e2e-wf-" + Guid.NewGuid().ToString("N"));
        var dataRoot = Path.Combine(Path.GetTempPath(), $"ItrqTool-{q}-identity-e2e-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        Directory.CreateDirectory(dataRoot);

        var workbooks = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", $"{q}-identity");
        Directory.CreateDirectory(workbooks);
        var currentPath = Path.Combine(workbooks, $"{q}_current_template.xlsx");
        var previousPath = Path.Combine(workbooks, $"{q}_previous_template.xlsx");
        string renumbered;
        switch (q)
        {
            case "clq":
            {
                var cur = ClqStructureLoader.Load(StructureJson("clq-v01.json"));
                var prv = ClqStructureLoader.Load(StructureJson("clq-v02.json"));
                var questions = ClqQuestions(prv);
                renumbered = "C-NEW";
                WriteClq(currentPath, cur, questions.Select(x => x.Row == 6 ? x with { Id = renumbered } : x));
                WriteClq(previousPath, prv, questions);
                break;
            }
            case "rlq":
            {
                var cur = RlqStructureLoader.Load(StructureJson("rlq-v02.json"));
                var prv = RlqStructureLoader.Load(StructureJson("rlq-v01.json"));
                var questions = RlqQuestions(prv);
                renumbered = "R-NEW";
                WriteRlq(currentPath, cur, questions.Select(x => x.Row == 4 ? x with { Id = renumbered } : x));
                WriteRlq(previousPath, prv, questions);
                break;
            }
            default:
            {
                var cur = GdStructureLoader.Load(StructureJson("gd-v02.json"), "v02");
                var prv = GdStructureLoader.Load(StructureJson("gd-v01.json"), "v01");
                var questions = GdQuestions(prv);
                renumbered = "G-NEW";
                WriteGd(currentPath, cur, questions.Select(x => x.Row == 11 ? x with { Id = renumbered } : x));
                WriteGd(previousPath, prv, questions);
                break;
            }
        }

        File.Copy(Path.Combine(solutionRoot, "workflows", $"{q}-identity-check-trial.json"),
            Path.Combine(workflowsDir, $"{q}-identity-check-trial.json"));

        try
        {
            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, dataRoot);
            using var sp = services.BuildServiceProvider();

            var load = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            load.Failures.Should().BeEmpty("the trial workflow JSON must load without errors");
            var workflow = load.Workflows.Single(w => w.HierarchicalPath == $"{q}-identity-check-trial");
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(workflow);

            TaskResult? last = null;
            while (session.Status != WorkflowSessionStatus.Completed)
            {
                last = await session.RunCurrentTaskAsync();
                last.Succeeded.Should().BeTrue(string.Join("; ", last.Messages.Select(m => m.Text)));
            }

            var report = ReadReport(Path.Combine(session.WorkingDirectory, $"{q}-identity-check.html"));
            report.StructureProblems.Should().BeEmpty();
            Flagged(report).Should().Equal(("question", null, renumbered, "new-id-lookalike"));
            last!.Messages.Should().Contain(m => m.Severity == MessageSeverity.Warning && m.Text.StartsWith("1 id(s) to review"));
        }
        finally
        {
            try { Directory.Delete(workflowsDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(dataRoot, recursive: true); } catch (IOException) { }
        }
    }
}
