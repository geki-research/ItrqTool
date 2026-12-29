namespace ItrqTool.Presentation.Services;

/// <summary>What the user answered when asked about unsaved changes.</summary>
public enum SaveChoice
{
    /// <summary>Save the changes.</summary>
    Save,

    /// <summary>Throw the changes away.</summary>
    Discard,

    /// <summary>Do not continue.</summary>
    Cancel,
}

/// <summary>File and folder pickers, message boxes and Explorer; replaced by a fake in tests.</summary>
public interface IFileDialogService
{
    /// <summary>Lets the user pick a file; null when cancelled.</summary>
    string? PickFile(string initialDirectory, string title);

    /// <summary>Lets the user pick a file to save to (asking before replacing an existing one); null when cancelled.</summary>
    string? PickSaveFile(string initialDirectory, string fileName, string title);

    /// <summary>Lets the user pick a folder; null when cancelled.</summary>
    string? PickFolder(string initialDirectory, string title);

    /// <summary>Asks a yes/no question; true for yes. <paramref name="defaultYes"/>: which button Enter presses.</summary>
    bool Confirm(string title, string message, bool defaultYes = true);

    /// <summary>Asks Save / Discard / Cancel.</summary>
    SaveChoice AskSaveDiscardCancel(string title, string message);

    /// <summary>Shows a message.</summary>
    void ShowMessage(string title, string message);

    /// <summary>Shows a file (selected) or a folder in Explorer.</summary>
    void RevealInExplorer(string path);
}
