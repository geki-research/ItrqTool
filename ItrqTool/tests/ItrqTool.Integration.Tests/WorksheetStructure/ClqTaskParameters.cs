using System.IO;

using ItrqTool.Tasks.QuestionnaireStructure;

namespace ItrqTool.Integration.Tests.WorksheetStructure;

/// <summary>
/// The node parameters of a CLQ validation task as the trial workflows state them: the production structure file
/// for both years (<c>configs/clq-vNN.json</c>, absolute) plus the production task settings — the same values as
/// the legacy <c>clq-vNN-validation-config.json</c> (pinned by <c>StructureFileLegacyParityTests</c>).
/// </summary>
public static class ClqTaskParameters
{
    public static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }

    /// <summary>The production CLQ structure file of <paramref name="version"/>.</summary>
    public static string StructurePath(string version) =>
        Path.Combine(SolutionRoot(), "configs", $"clq-{version}.json");

    /// <summary>Row → name of every chapter and section header the production structure file declares.</summary>
    public static IReadOnlyDictionary<int, string> DeclaredHeaderNames(string version) =>
        ClqStructureLoader.Load(File.ReadAllText(StructurePath(version)), version)
            .NameExpectations().ToDictionary(e => e.Row, e => e.ExpectedName);

    /// <summary>Structure files (both years: the production file) plus the production settings.</summary>
    public static Dictionary<string, string> For(string version)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["currentStructureFullFilename"]  = StructurePath(version),
            ["previousStructureFullFilename"] = StructurePath(version),
            ["allowedAnswers"]                = "1;2;3;4",
            ["deviationThreshold"]            = "2",
            ["checkLastYearsAnswerColumn"]    = "true",
        };
        if (version == "v02")
            parameters["allowedStabilityAnswers"] = "Yes;No";
        return parameters;
    }
}
