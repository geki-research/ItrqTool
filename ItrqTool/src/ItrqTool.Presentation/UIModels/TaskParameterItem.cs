namespace ItrqTool.Presentation.UIModels;

public record TaskParameterItem(string Key, string Value)
{
    /// <summary>The full path the value resolves to (like ConfigPathResolver); empty unless it is an existing .json file.</summary>
    public string ResolvedPath { get; init; } = string.Empty;

    /// <summary>True when the resolved path is an existing .json file that the editor can open.</summary>
    public bool CanEdit { get; init; }

    /// <summary>
    /// What Open folder shows in Explorer: the resolved path of an existing file (its folder opens with the file
    /// selected) or of an existing folder; empty when the path exists neither way.
    /// </summary>
    public string FolderTarget { get; init; } = string.Empty;

    /// <summary>True when <see cref="FolderTarget"/> is set.</summary>
    public bool CanOpenFolder { get; init; }

    /// <summary>The tooltip of the Open folder button.</summary>
    public string OpenFolderToolTip { get; init; } = string.Empty;
}
