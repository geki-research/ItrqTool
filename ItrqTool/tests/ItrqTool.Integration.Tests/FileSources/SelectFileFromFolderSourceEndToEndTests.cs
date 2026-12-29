using System.IO;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Presentation;

namespace ItrqTool.Integration.Tests.FileSources;

/// <summary>
/// SelectFileFromFolderSource → StaticFileSink through the real object graph: the source keeps the
/// selected file's name ([[fileNameInclExt]]), the session records the reported path, and the sink
/// receives that file.
/// </summary>
public sealed class SelectFileFromFolderSourceEndToEndTests
{
    [Fact]
    public async Task KeptName_FlowsToDownstreamTask()
    {
        var root = Path.Combine(Path.GetTempPath(), "ItrqTool-integration", Guid.NewGuid().ToString("N"));
        var workflowsDir = Path.Combine(root, "workflows");
        var dataRoot = Path.Combine(root, "data");
        var sourceDir = Path.Combine(root, "responses");
        var destinationDir = Path.Combine(root, "placed");
        Directory.CreateDirectory(workflowsDir);
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(sourceDir);

        try
        {
            foreach (var name in new[] { "resp_2024.xlsx", "resp_2025.xlsx", "resp_2026.xlsx", "notes.txt" })
                File.WriteAllText(Path.Combine(sourceDir, name), name);

            var workflow = new JsonObject
            {
                ["hierarchicalPath"] = "select-source-e2e",
                ["name"] = "Select Source",
                ["tasks"] = new JsonArray(
                    new JsonObject
                    {
                        ["id"] = "load-previous-response",
                        ["type"] = "SelectFileFromFolderSource",
                        ["inputs"] = new JsonObject(),
                        ["outputs"] = new JsonObject { ["output"] = "[[fileNameInclExt]]" },
                        ["parameters"] = new JsonObject
                        {
                            ["sourceFolder"] = sourceDir,
                            ["extension"] = "xlsx",
                            ["sortOrder"] = "descending",
                            ["rank"] = "2",
                        },
                    },
                    new JsonObject
                    {
                        ["id"] = "place",
                        ["type"] = "StaticFileSink",
                        ["inputs"] = new JsonObject { ["input"] = "load-previous-response.output" },
                        ["outputs"] = new JsonObject(),
                        ["parameters"] = new JsonObject
                        {
                            ["destinationFolder"] = destinationDir,
                            ["destinationFileName"] = "placed.xlsx",
                        },
                    }),
            };
            File.WriteAllText(Path.Combine(workflowsDir, "select-source.json"), workflow.ToJsonString());

            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, dataRoot);
            using var sp = services.BuildServiceProvider();

            var loadResult = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            loadResult.Failures.Should().BeEmpty();
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(loadResult.Workflows.Single());

            while (session.Status != WorkflowSessionStatus.Completed)
            {
                var result = await session.RunCurrentTaskAsync();
                result.Succeeded.Should().BeTrue(because: string.Join(" | ", result.Messages.Select(m => m.Text)));
            }

            Directory.GetFiles(session.WorkingDirectory).Select(Path.GetFileName)
                .Should().BeEquivalentTo(["resp_2025.xlsx"],
                    because: "the selected file keeps its name in the working directory");
            File.ReadAllText(Path.Combine(destinationDir, "placed.xlsx")).Should().Be("resp_2025.xlsx",
                because: "the sink must receive the path the source reported, not the declared placeholder");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    // The unit returned its questionnaire under the same name in both years.
    [Fact]
    public async Task SameNameInTwoFolders_SecondTaskFailsAndTheFirstFileStays()
    {
        var root = Path.Combine(Path.GetTempPath(), "ItrqTool-integration", Guid.NewGuid().ToString("N"));
        var workflowsDir = Directory.CreateDirectory(Path.Combine(root, "workflows")).FullName;
        var current = Directory.CreateDirectory(Path.Combine(root, "this year")).FullName;
        var previous = Directory.CreateDirectory(Path.Combine(root, "last year")).FullName;
        try
        {
            File.WriteAllText(Path.Combine(current, "Unit A.xlsx"), "this year");
            File.WriteAllText(Path.Combine(previous, "Unit A.xlsx"), "last year");
            JsonObject Source(string id, string folder) => new()
            {
                ["id"] = id,
                ["type"] = "SelectFileFromFolderSource",
                ["inputs"] = new JsonObject(),
                ["outputs"] = new JsonObject { ["output"] = "[[fileNameInclExt]]" },
                ["parameters"] = new JsonObject
                {
                    ["sourceFolder"] = folder, ["extension"] = "xlsx", ["sortOrder"] = "ascending",
                },
            };
            var workflow = new JsonObject
            {
                ["hierarchicalPath"] = "same-name-e2e",
                ["name"] = "Same name",
                ["tasks"] = new JsonArray(Source("load-current", current), Source("load-previous", previous)),
            };
            File.WriteAllText(Path.Combine(workflowsDir, "wf.json"), workflow.ToJsonString());

            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, Path.Combine(root, "data"));
            using var sp = services.BuildServiceProvider();
            var loaded = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            loaded.Failures.Should().BeEmpty();
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(loaded.Workflows.Single());

            (await session.RunCurrentTaskAsync()).Succeeded.Should().BeTrue();
            var second = await session.RunCurrentTaskAsync();

            second.Succeeded.Should().BeFalse();
            second.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
                .Which.Text.Should().Contain("'load-current'").And.Contain("'load-previous'").And.Contain("\"Unit A.xlsx\"");
            File.ReadAllText(Path.Combine(session.WorkingDirectory, "Unit A.xlsx")).Should().Be("this year");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
