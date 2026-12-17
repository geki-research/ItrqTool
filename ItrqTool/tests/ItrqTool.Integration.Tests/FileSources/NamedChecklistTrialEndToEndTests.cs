using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Integration.Tests.RlqV02;
using ItrqTool.Presentation;

namespace ItrqTool.Integration.Tests.FileSources;

/// <summary>
/// Runs the committed <c>workflows/rlq-v02-named-checklist-trial.json</c>: SelectFileFromFolderSource picks
/// the newest current response and keeps its name, RLQ v02 validates it, FeedbackChecklistAssembler names
/// the checklist <c>[[load-current-response.output:fileNameExclExt]]_[[runTimestamp]].xlsx</c>, and
/// StaticFileSink places it unchanged (<c>[[fileNameInclExt]]</c>) in <c>checklist-output/rlq-v02-named</c>.
/// Workbooks and the synthetic structure file are staged under BaseDirectory, as in the RLQ v02 trial.
/// </summary>
public sealed class NamedChecklistTrialEndToEndTests
{
    private const string WorkflowFileName = "rlq-v02-named-checklist-trial.json";
    private const string NewestResponse = "RLQ response OU-17 2026-12-15";

    private static DirectoryInfo FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }

    [Fact]
    public async Task CommittedTrial_ChecklistIsNamedAfterThePickedResponse_AndPlacedUnderThatName()
    {
        var solutionRoot = FindSolutionRoot();

        // ── Stage workbooks: two current responses (the newest by name is picked), template, previous.
        var trialDir = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "rlq-v02-named");
        var responsesDir = Path.Combine(trialDir, "responses");
        var placedDir = Path.Combine(AppContext.BaseDirectory, "checklist-output", "rlq-v02-named");
        if (Directory.Exists(trialDir)) Directory.Delete(trialDir, recursive: true);
        if (Directory.Exists(placedDir)) Directory.Delete(placedDir, recursive: true);
        Directory.CreateDirectory(responsesDir);
        RlqV02BaselineFactory.WriteCurrent(Path.Combine(responsesDir, "RLQ response OU-17 2026-12-01.xlsx"));
        RlqV02BaselineFactory.WriteCurrent(Path.Combine(responsesDir, NewestResponse + ".xlsx"));
        RlqV02BaselineFactory.WriteTemplate(Path.Combine(trialDir, "rlq_empty_template.xlsx"));
        RlqV02BaselineFactory.WritePrevious(Path.Combine(trialDir, "rlq_previous_response.xlsx"));

        var configsOut = Path.Combine(AppContext.BaseDirectory, "configs");
        Directory.CreateDirectory(configsOut);
        await File.WriteAllTextAsync(
            Path.Combine(configsOut, "rlq-v02-validation-trial-structure.json"),
            RlqV02BaselineFactory.SyntheticStructureJson);
        File.Copy(
            Path.Combine(solutionRoot.FullName, "configs", "feedback-checklist-assembler-config.json"),
            Path.Combine(configsOut, "feedback-checklist-assembler-config.json"), overwrite: true);

        var root = Path.Combine(Path.GetTempPath(), "ItrqTool-named-checklist-e2e", Guid.NewGuid().ToString("N"));
        var workflowsDir = Path.Combine(root, "workflows");
        var dataRoot = Path.Combine(root, "data");
        Directory.CreateDirectory(workflowsDir);
        Directory.CreateDirectory(dataRoot);

        try
        {
            File.Copy(Path.Combine(solutionRoot.FullName, "workflows", WorkflowFileName),
                      Path.Combine(workflowsDir, WorkflowFileName));

            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, dataRoot);
            using var sp = services.BuildServiceProvider();

            var loadResult = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            loadResult.Failures.Should().BeEmpty("the committed trial workflow must load");
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(loadResult.Workflows.Single());

            var before = DateTime.Now.AddSeconds(-1);
            while (session.Status != WorkflowSessionStatus.Completed)
            {
                var result = await session.RunCurrentTaskAsync();
                result.Succeeded.Should().BeTrue(
                    "task must succeed; messages: {0}", string.Join("; ", result.Messages.Select(m => m.Text)));
            }
            var after = DateTime.Now.AddSeconds(1);

            // ── The picked response keeps its name in the working folder.
            File.Exists(Path.Combine(session.WorkingDirectory, NewestResponse + ".xlsx")).Should().BeTrue();

            // ── The checklist is <picked name without extension>_<run timestamp>.xlsx.
            var pattern = new Regex("^" + Regex.Escape(NewestResponse) + @"_(\d{8}-\d{6})\.xlsx$");
            var checklist = Directory.GetFiles(session.WorkingDirectory)
                .Select(Path.GetFileName)
                .Should().ContainSingle(n => pattern.IsMatch(n!), "the checklist is named after the picked response")
                .Which!;
            var stamp = DateTime.ParseExact(pattern.Match(checklist).Groups[1].Value,
                OutputNamePlaceholders.RunTimestampFormat, CultureInfo.InvariantCulture);
            stamp.Should().BeOnOrAfter(before.AddTicks(-(before.Ticks % TimeSpan.TicksPerSecond)))
                .And.BeOnOrBefore(after, "[[runTimestamp]] is the time the assembler ran");

            // ── The sink places it under the same name.
            Directory.GetFiles(placedDir).Select(Path.GetFileName).Should().BeEquivalentTo([checklist]);
            new FileInfo(Path.Combine(placedDir, checklist)).Length.Should().BeGreaterThan(0);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
            try { Directory.Delete(trialDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(placedDir, recursive: true); } catch (IOException) { }
        }
    }
}
