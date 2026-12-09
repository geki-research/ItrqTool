using ItrqTool.Tasks.QuestionnaireValidation.Config;

namespace ItrqTool.Tasks.GeneralData;

/// <summary>
/// Loads a GD structure file (<c>configs/gd-vNN.json</c>) strictly: unknown properties and roles are
/// rejected, every error is collected, and the file must describe the expected GD version.
/// </summary>
public static class GdStructureLoader
{
    /// <summary>
    /// Parses and validates <paramref name="json"/> as the structure of GD
    /// <paramref name="expectedVersion"/> (e.g. "v01").
    /// </summary>
    /// <exception cref="ConfigException">The file is unparseable, null, or invalid.</exception>
    public static GdStructure Load(string json, string expectedVersion) =>
        ConfigLoader.Load<GdStructure>(json, s => s.Validate(expectedVersion));
}
