using System.IO;
using System.Text.Json.Nodes;

namespace ItrqTool.Integration.Tests.GdV01;

/// <summary>
/// Synthetic GD structure files for the task-based GD validation tests. Each is the PRODUCTION
/// structure file (<c>configs/gd-vNN.json</c>) with its five sections replaced by the two synthetic
/// sections of the GD fixtures (G-CO rows 3–9, G-ST rows 10–43). Deriving from the production file
/// keeps the sheet name, column letters and row-2 headers byte-identical to what the fixture writers
/// stamp, so the structure gate matches on the clean trio.
/// </summary>
public static class GdStructureTestJson
{
    /// <summary>The synthetic sections, identical to <c>GdV01WorkbookWriter.Config().Sections</c>.</summary>
    private const string SyntheticSections = """
        [
          { "headerRow": 3,  "firstDataRow": 4,  "lastDataRow": 9,  "expectedName": "G-CO", "materialChangeRequired": false },
          { "headerRow": 10, "firstDataRow": 11, "lastDataRow": 43, "expectedName": "G-ST", "materialChangeRequired": true }
        ]
        """;

    /// <summary>The production structure file of <paramref name="version"/> with the synthetic sections.</summary>
    public static string WithSyntheticSections(string version)
    {
        var root = JsonNode.Parse(File.ReadAllText(ProductionPath(version)))!.AsObject();
        root["sections"] = JsonNode.Parse(SyntheticSections);
        return root.ToJsonString();
    }

    /// <summary>Absolute path of <c>configs/gd-&lt;version&gt;.json</c> in the solution.</summary>
    public static string ProductionPath(string version) =>
        Path.Combine(SolutionRoot(), "configs", $"gd-{version}.json");

    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }
}
