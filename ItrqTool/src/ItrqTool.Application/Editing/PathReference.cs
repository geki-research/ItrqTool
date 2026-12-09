namespace ItrqTool.Application.Editing;

/// <summary>
/// Resolves a path string found in a file the way the tasks resolve a configuration path (ConfigPathResolver): an
/// absolute path stays, a relative path is resolved against the application directory; blank stays blank.
/// </summary>
public static class PathReference
{
    /// <summary>Resolves <paramref name="value"/> against <paramref name="baseDirectory"/>.</summary>
    public static string Resolve(string value, string baseDirectory)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(baseDirectory);
        return string.IsNullOrWhiteSpace(value) || Path.IsPathRooted(value)
            ? value
            : Path.Combine(baseDirectory, value);
    }

    /// <summary>The full path, or null when <paramref name="value"/> is blank or not a valid path.</summary>
    public static string? TryGetFullPath(string value, string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(Resolve(value, baseDirectory));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
