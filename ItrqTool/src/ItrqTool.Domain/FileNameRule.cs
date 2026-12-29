namespace ItrqTool.Domain;

/// <summary>
/// What a plain Windows file or folder name may look like. One rule for the segments of a workflow's
/// <c>hierarchicalPath</c>, its <c>name</c> and the output file names of its tasks.
/// </summary>
public static class FileNameRule
{
    // Windows-illegal file-name characters; '/', '\' and ':' would also turn a name into a path.
    private static readonly char[] IllegalChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// Null when <paramref name="name"/> is a legal name; otherwise the reason, to follow the quoted name in a message
    /// ("contains an illegal path character ('?')"). An empty name is reported as <paramref name="whenEmpty"/>.
    /// </summary>
    public static string? DescribeViolation(string name, string whenEmpty = "is empty")
    {
        if (string.IsNullOrWhiteSpace(name))
            return whenEmpty;

        foreach (var c in name)
        {
            if (c < ' ')
                return "contains a control character";
            if (Array.IndexOf(IllegalChars, c) >= 0)
                return $"contains an illegal path character ('{c}')";
        }

        if (name[^1] is '.' or ' ')
            return "ends with a trailing '.' or space";

        var dotIndex = name.IndexOf('.');
        var baseName = dotIndex >= 0 ? name[..dotIndex] : name;
        if (ReservedDeviceNames.Contains(baseName))
            return $"is a reserved device name ('{baseName}')";

        return null;
    }
}
