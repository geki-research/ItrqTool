using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;
using ItrqTool.Presentation;

namespace ItrqTool.Integration.Tests.PublishAssets;

/// <summary>
/// Drift guard for the end-user README shipped by publish.ps1 / publish_multifile.ps1.
/// <c>publish-assets/README.html</c> carries a task library as a JSON block
/// (<c>&lt;script type="application/json" id="task-library"&gt;</c>); the page renders a card and a
/// copyable workflow-node skeleton from each entry. These tests keep that library in step with the
/// registered tasks, the committed trial workflows, the shipped configs, and the workflow loader.
/// </summary>
public sealed class ReadmeTaskLibraryTests
{
    // NoOp is a test/placeholder task and deliberately not offered to end users.
    private static readonly string[] HiddenTaskTypes = ["NoOp"];

    private static readonly string[] Families = ["Files", "Diff", "Validation", "Reporting", "Inject"];

    // Accepts any number of inputs under any key (findings01, findings02, ...).
    private const string FreeInputKeysTaskType = "FeedbackChecklistAssembler";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record LibraryKey(string Key, string Description, string Example);

    private sealed record LibraryParameter(string Key, bool Required, string Description, string Example);

    private sealed record LibraryEntry(
        string Type,
        string Family,
        string Title,
        string Summary,
        string SuggestedId,
        IReadOnlyList<LibraryKey> Inputs,
        IReadOnlyList<LibraryKey> Outputs,
        IReadOnlyList<LibraryParameter> Parameters,
        IReadOnlyList<string> Configs);

    private static DirectoryInfo FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }

    private static IReadOnlyList<LibraryEntry> LoadLibrary()
    {
        var path = Path.Combine(FindSolutionRoot().FullName, "publish-assets", "README.html");
        File.Exists(path).Should().BeTrue(because: $"the README source must exist at {path}");

        var match = Regex.Match(
            File.ReadAllText(path),
            """<script type="application/json" id="task-library">(.*?)</script>""",
            RegexOptions.Singleline);
        match.Success.Should().BeTrue(because: "README.html must contain the task-library JSON block");

        return JsonSerializer.Deserialize<List<LibraryEntry>>(match.Groups[1].Value, JsonOptions)
               ?? throw new InvalidOperationException("The task-library block deserialized to null.");
    }

    private static IReadOnlyList<string> RegisteredTaskTypes()
    {
        var root = Path.Combine(Path.GetTempPath(), "ItrqTool-integration", Guid.NewGuid().ToString("N"));
        var workflowsDir = Path.Combine(root, "workflows");
        Directory.CreateDirectory(workflowsDir);
        try
        {
            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, Path.Combine(root, "data"));
            using var sp = services.BuildServiceProvider();
            return sp.GetServices<IWorkflowTask>().Select(t => t.TaskType).ToList();
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// The node the page's <c>skeletonOf</c> renders: id, type, inputs, outputs, and only the
    /// REQUIRED parameters (the property is omitted when there are none). Keep the two in step.
    /// </summary>
    private static JsonObject Skeleton(LibraryEntry entry)
    {
        var inputs = new JsonObject();
        foreach (var i in entry.Inputs) inputs[i.Key] = i.Example;
        var outputs = new JsonObject();
        foreach (var o in entry.Outputs) outputs[o.Key] = o.Example;

        var node = new JsonObject
        {
            ["id"] = entry.SuggestedId,
            ["type"] = entry.Type,
            ["inputs"] = inputs,
            ["outputs"] = outputs,
        };
        var required = entry.Parameters.Where(p => p.Required).ToList();
        if (required.Count > 0)
        {
            var parameters = new JsonObject();
            foreach (var p in required) parameters[p.Key] = p.Example;
            node["parameters"] = parameters;
        }
        return node;
    }

    [Fact]
    public void Library_ListsEveryRegisteredTaskType_ExceptNoOp()
    {
        var library = LoadLibrary();
        var expected = RegisteredTaskTypes().Except(HiddenTaskTypes).ToList();

        library.Select(e => e.Type).Should().OnlyHaveUniqueItems();
        library.Select(e => e.Type).Should().BeEquivalentTo(expected,
            because: "every task a workflow can use must have exactly one entry in publish-assets/README.html");
    }

    [Fact]
    public void Library_Entries_AreComplete()
    {
        foreach (var e in LoadLibrary())
        {
            var because = $"entry '{e.Type}' must be complete";
            e.Family.Should().BeOneOf(Families, because);
            e.Title.Should().NotBeNullOrWhiteSpace(because);
            e.Summary.Should().NotBeNullOrWhiteSpace(because);
            e.SuggestedId.Should().NotBeNullOrWhiteSpace(because);
            e.Inputs.Should().NotBeNull(because);
            e.Outputs.Should().NotBeNull(because);
            e.Parameters.Should().NotBeNull(because);
            e.Configs.Should().NotBeNull(because);

            e.Inputs.Select(i => i.Key).Should().OnlyHaveUniqueItems(because);
            e.Outputs.Select(o => o.Key).Should().OnlyHaveUniqueItems(because);
            e.Parameters.Select(p => p.Key.ToUpperInvariant()).Should().OnlyHaveUniqueItems(because);

            foreach (var k in e.Inputs.Concat(e.Outputs))
            {
                k.Description.Should().NotBeNullOrWhiteSpace(because);
                k.Example.Should().NotBeNullOrWhiteSpace(because);
            }
            foreach (var p in e.Parameters)
            {
                p.Description.Should().NotBeNullOrWhiteSpace(because);
                p.Example.Should().NotBeNullOrWhiteSpace(because);
            }
        }
    }

    [Fact]
    public void Library_Keys_MatchTheCommittedTrialWorkflows()
    {
        var library = LoadLibrary().ToDictionary(e => e.Type);
        var workflowsDir = Path.Combine(FindSolutionRoot().FullName, "workflows");
        var checkedNodes = 0;

        foreach (var file in Directory.GetFiles(workflowsDir, "*.json"))
        {
            var tasks = JsonNode.Parse(File.ReadAllText(file))!["tasks"]!.AsArray();
            foreach (var task in tasks)
            {
                var type = task!["type"]!.GetValue<string>();
                if (!library.TryGetValue(type, out var entry))
                    continue;   // NoOp or an unknown type; the registry test covers coverage

                var where = $"{Path.GetFileName(file)} node '{task["id"]}' ({type})";
                var inputKeys = task["inputs"]!.AsObject().Select(kv => kv.Key).ToList();
                var outputKeys = task["outputs"]!.AsObject().Select(kv => kv.Key).ToList();
                var parameterKeys = (task["parameters"]?.AsObject().Select(kv => kv.Key) ?? Enumerable.Empty<string>())
                    .Select(k => k.ToUpperInvariant()).ToList();

                if (type == FreeInputKeysTaskType)
                    entry.Inputs.Should().NotBeEmpty(because: where);
                else
                    entry.Inputs.Select(i => i.Key).Should().BeEquivalentTo(inputKeys,
                        because: $"the library's input keys must match {where}");

                entry.Outputs.Select(o => o.Key).Should().BeEquivalentTo(outputKeys,
                    because: $"the library's output keys must match {where}");

                if (parameterKeys.Count > 0)
                    entry.Parameters.Select(p => p.Key.ToUpperInvariant()).Should().Contain(parameterKeys,
                        because: $"every parameter used by {where} must be documented in the library");

                checkedNodes++;
            }
        }

        checkedNodes.Should().BePositive();
    }

    [Fact]
    public void Library_ShippedConfigNames_Exist()
    {
        var configsDir = Path.Combine(FindSolutionRoot().FullName, "configs");

        foreach (var e in LoadLibrary())
        {
            foreach (var name in e.Configs)
                File.Exists(Path.Combine(configsDir, name)).Should().BeTrue(
                    because: $"entry '{e.Type}' names shipped config '{name}'");

            foreach (var p in e.Parameters.Where(p => p.Example.StartsWith("configs/", StringComparison.Ordinal)))
                File.Exists(Path.Combine(configsDir, p.Example["configs/".Length..])).Should().BeTrue(
                    because: $"entry '{e.Type}' parameter '{p.Key}' uses '{p.Example}' as its example");
        }
    }

    [Fact]
    public void Library_Skeletons_LoadAsWorkflowNodes()
    {
        var root = Path.Combine(Path.GetTempPath(), "ItrqTool-integration", Guid.NewGuid().ToString("N"));
        var loader = new JsonWorkflowLoader(
            Path.Combine(root, "workflows"), Path.Combine(root, "data"), NullLogger<JsonWorkflowLoader>.Instance);

        foreach (var entry in LoadLibrary())
        {
            var node = Skeleton(entry);

            // One stub upstream node per referenced task id, carrying every referenced output key.
            var stubs = new JsonArray();
            foreach (var group in entry.Inputs
                         .Select(i => i.Example.Split('.', 2))
                         .GroupBy(parts => parts[0]))
            {
                var outputs = new JsonObject();
                foreach (var parts in group)
                    outputs[parts.Length > 1 ? parts[1] : "output"] = $"{group.Key}.xlsx";
                stubs.Add(new JsonObject
                {
                    ["id"] = group.Key,
                    ["type"] = "StaticFileSource",
                    ["inputs"] = new JsonObject(),
                    ["outputs"] = outputs,
                    ["parameters"] = new JsonObject { ["sourcePath"] = "stub.xlsx" },
                });
            }
            stubs.Add(node);

            var workflow = new JsonObject
            {
                ["hierarchicalPath"] = "readme-skeleton-check",
                ["name"] = entry.Type,
                ["tasks"] = stubs,
            };

            loader.Check(workflow.ToJsonString(), $"{entry.Type}.json").Should().BeNull(
                because: $"the copied skeleton of '{entry.Type}' must load as a workflow node");
        }
    }
}
