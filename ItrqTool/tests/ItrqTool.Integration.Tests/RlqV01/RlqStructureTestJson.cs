using System.IO;
using System.Text.Json.Nodes;

namespace ItrqTool.Integration.Tests.RlqV01;

/// <summary>
/// Synthetic RLQ structure files for the task-based RLQ validation tests. Each is the PRODUCTION
/// structure file (<c>configs/rlq-vNN.json</c>) with its four sections replaced by the two synthetic
/// sections of the RLQ fixtures (header rows 5 and 12, questions 6–10 and 13). Deriving from the
/// production file keeps the sheet name, column letters and row-2 headers byte-identical to what the
/// fixture writers stamp, so the structure gate matches on the clean trio.
/// </summary>
public static class RlqStructureTestJson
{
    /// <summary>The synthetic sections, identical to <c>RlqV01WorkbookWriter.Config().SectionRows</c>.</summary>
    private const string SyntheticSections = """
        [
          { "headerRow": 5,  "firstDataRow": 6,  "lastDataRow": 10, "expectedName": "Section One" },
          { "headerRow": 12, "firstDataRow": 13, "lastDataRow": 13, "expectedName": "Section Two" }
        ]
        """;

    /// <summary>The production structure file of <paramref name="version"/> with the synthetic sections.</summary>
    public static string WithSyntheticSections(string version) =>
        WithSections(version, JsonNode.Parse(SyntheticSections)!);

    /// <summary>The production structure file of <paramref name="version"/> with <paramref name="sections"/>.</summary>
    public static string WithSections(string version, JsonNode sections)
    {
        var root = JsonNode.Parse(File.ReadAllText(ProductionPath(version)))!.AsObject();
        root["sections"] = sections;
        return root.ToJsonString();
    }

    /// <summary>Absolute path of <c>configs/rlq-&lt;version&gt;.json</c> in the solution.</summary>
    public static string ProductionPath(string version) =>
        Path.Combine(SolutionRoot(), "configs", $"rlq-{version}.json");

    /// <summary>
    /// The node parameters of an RLQ validation task: both structure files (one file named twice
    /// unless <paramref name="previousStructurePath"/> is given) and the fixtures' task settings
    /// (threshold 0.25; v02 also the trigger list).
    /// </summary>
    public static Dictionary<string, string> TaskParameters(
        string version, string structurePath, string? previousStructurePath = null, string triggers = "Yes")
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["currentStructureFullFilename"]  = structurePath,
            ["previousStructureFullFilename"] = previousStructurePath ?? structurePath,
            ["deviationThreshold"]            = "0.25",
        };
        if (version == "v02")
            parameters["materialChangeExplanationTriggers"] = triggers;
        return parameters;
    }

    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }
}
