using ItrqTool.Application.Editing;

namespace ItrqTool.Presentation.Services;

/// <summary>The text surface of one editor tab (implemented around that tab's TextBox); lets view models stay testable.</summary>
public interface IEditorSurface
{
    /// <summary>The current selection: start offset and length (a caret is a selection of length 0).</summary>
    (int Start, int Length) GetSelection();

    /// <summary>Applies an edit as one undoable change and puts the caret after the replacement.</summary>
    void Apply(TextEdit edit);

    /// <summary>Moves the caret to <paramref name="offset"/> and scrolls it into view.</summary>
    void GoTo(int offset);
}

/// <summary>Runs a check after a quiet period (debounce); tests call the check directly or use an immediate scheduler.</summary>
public interface ICheckScheduler
{
    /// <summary>Requests <paramref name="check"/>; a newer request replaces a pending one.</summary>
    void Request(Action check);
}

/// <summary>Runs the check at once (default for tests and when no scheduler is given).</summary>
public sealed class ImmediateCheckScheduler : ICheckScheduler
{
    /// <inheritdoc />
    public void Request(Action check) => check();
}

/// <summary>The editor window as seen by the rest of the UI.</summary>
public interface IJsonEditorService
{
    /// <summary>Opens the file in the editor (a tab per file; an open file's tab is selected) and shows the window.</summary>
    void Open(string fullPath, EditorFileRole role, string? parameterName);

    /// <summary>Raised with the full path after a file was saved.</summary>
    event Action<string>? FileSaved;

    /// <summary>True when the file is open in a tab of the editor (full path, case-insensitive).</summary>
    bool IsOpen(string fullPath);

    /// <summary>Asks about every unsaved tab; false when the user cancelled (the application must not close).</summary>
    bool ConfirmCloseAll();
}
