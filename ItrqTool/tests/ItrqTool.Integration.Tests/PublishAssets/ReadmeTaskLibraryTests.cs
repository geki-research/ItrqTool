using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;
using ItrqTool.Presentation;
using ItrqTool.Tasks.ControlLevelQuestionDiff;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.GeneralDataDiff;
using ItrqTool.Tasks.RiskLevelQuestionDiff;
using ItrqTool.Tasks.StaticValidationRuleInject;
using ItrqTool.Tasks.StaticValueInject;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Integration.Tests.PublishAssets;

/// <summary>
/// Drift guard for the end-user README shipped by publish.ps1 / publish_multifile.ps1.
/// <c>publish-assets/README.html</c> carries a task library as a JSON block
/// (<c>&lt;script type="application/json" id="task-library"&gt;</c>); the page renders a card
/// from each entry and, in its side panel, a copyable workflow-node skeleton plus an example of every
/// JSON file the user has to supply (<c>files</c>). These tests keep that library in step with the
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

    private sealed record LibraryFile(
        IReadOnlyList<string> Parameters, string Title, string Notes, JsonElement Json);

    private sealed record LibraryEntry(
        string Type,
        string Family,
        string Title,
        string Summary,
        string SuggestedId,
        IReadOnlyList<LibraryKey> Inputs,
        IReadOnlyList<LibraryKey> Outputs,
        IReadOnlyList<LibraryParameter> Parameters,
        IReadOnlyList<string> Configs,
        IReadOnlyList<LibraryFile>? Files = null);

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
    /// The node the page's <c>skeletonOf</c> renders: id, type, inputs, outputs, and the required
    /// parameters, plus the optional ones when <paramref name="includeOptional"/> is set (the property
    /// is omitted when there are none). Keep the two in step.
    /// </summary>
    private static JsonObject Skeleton(LibraryEntry entry, bool includeOptional)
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
        var listed = entry.Parameters.Where(p => p.Required || includeOptional).ToList();
        if (listed.Count > 0)
        {
            var parameters = new JsonObject();
            foreach (var p in listed) parameters[p.Key] = p.Example;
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
        foreach (var includeOptional in new[] { false, true })
        {
            var node = Skeleton(entry, includeOptional);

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
                because: $"the copied skeleton of '{entry.Type}' (optional parameters: {includeOptional}) must load as a workflow node");
        }
    }

    [Fact]
    public void Library_Files_CoverEveryJsonFileTheUserSupplies()
    {
        foreach (var e in LoadLibrary())
        {
            // A "...FullFilename" parameter names a JSON file, except the workbooks of the diff tasks. When
            // its example is a shipped config the user has the file; otherwise the page must show its format.
            var userSupplied = e.Parameters
                .Where(p => p.Key.EndsWith("FullFilename", StringComparison.Ordinal)
                            && !p.Key.EndsWith("WorkbookFullFilename", StringComparison.Ordinal)
                            && !p.Example.StartsWith("configs/", StringComparison.Ordinal))
                .Select(p => p.Key);
            var files = e.Files ?? [];

            files.SelectMany(f => f.Parameters).Should().BeEquivalentTo(userSupplied,
                because: $"entry '{e.Type}' must show an example of every JSON file the app does not ship");
            foreach (var f in files)
            {
                f.Title.Should().NotBeNullOrWhiteSpace(because: $"a file of '{e.Type}' needs a title");
                f.Notes.Should().NotBeNullOrWhiteSpace(because: $"a file of '{e.Type}' needs notes");
            }
        }
    }

    [Fact]
    public void Library_FileExamples_AreAcceptedByTheApp()
    {
        // The diff tasks ignore unknown properties; here they are rejected, to catch a typo in the page.
        var strict = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };

        foreach (var e in LoadLibrary())
        foreach (var file in e.Files ?? [])
        {
            var json = file.Json.GetRawText();
            var because = $"the '{file.Title}' example of '{e.Type}' must be valid";
            switch (e.Type)
            {
                case "ControlLevelQuestionDiff":
                    JsonSerializer.Deserialize<ControlLevelQuestionsConfig>(json, strict)!
                        .ParsedSections.Should().NotBeEmpty(because);
                    break;
                case "RiskLevelQuestionDiff":
                    JsonSerializer.Deserialize<RiskLevelQuestionsConfig>(json, strict)!
                        .ParsedSections.Should().NotBeEmpty(because);
                    break;
                case "GeneralDataDiff":
                    JsonSerializer.Deserialize<GeneralDataConfig>(json, strict)!
                        .ParsedSections.Should().NotBeEmpty(because);
                    break;
                case "GeneralDataValidation_v01":
                    AllowedEmptyAnswerList.Load(json, new WorksheetSchemaRef("gd", "v01"))
                        .Keys.Should().NotBeEmpty(because);
                    break;
                case "GeneralDataValidation_v02_prev_v01":
                    AllowedEmptyAnswerList.Load(json, new WorksheetSchemaRef("gd", "v02"))
                        .Keys.Should().NotBeEmpty(because);
                    break;
                case "ControlLevelQuestionValidation_v01":
                case "ControlLevelQuestionValidation_v01_prev_v02":
                    AllowedEmptyAnswerList.Load(json, new WorksheetSchemaRef("clq", "v01"))
                        .Keys.Should().NotBeEmpty(because);
                    break;
                case "ControlLevelQuestionValidation_v02":
                case "ControlLevelQuestionValidation_v02_prev_v01":
                    AllowedEmptyAnswerList.Load(json, new WorksheetSchemaRef("clq", "v02"))
                        .Keys.Should().NotBeEmpty(because);
                    break;
                case "RiskLevelQuestionValidation_v01":
                    AllowedEmptyAnswerList.Load(json, new WorksheetSchemaRef("rlq", "v01"))
                        .Keys.Should().NotBeEmpty(because);
                    break;
                case "RiskLevelQuestionValidation_v02":
                case "RiskLevelQuestionValidation_v02_prev_v01":
                    AllowedEmptyAnswerList.Load(json, new WorksheetSchemaRef("rlq", "v02"))
                        .Keys.Should().NotBeEmpty(because);
                    break;
                case "StaticValueInject":
                    var parsed = StaticValueFileParser.Parse(json);
                    parsed.Errors.Should().BeEmpty(because);
                    parsed.Sheets.Should().NotBeEmpty(because);
                    break;
                case "StaticValidationRuleInject":
                    var rules = StaticValidationRuleFileParser.Parse(json);
                    rules.Errors.Should().BeEmpty(because);
                    rules.Sheets.Should().NotBeEmpty(because);
                    break;
                default:
                    Assert.Fail($"No check for the '{file.Title}' example of '{e.Type}'; add one here.");
                    break;
            }
        }
    }
}
