using ItrqTool.Presentation.Services;

namespace ItrqTool.Integration.Tests;

/// <summary>Records what the view models ask of the dialogs and answers from settable properties.</summary>
internal sealed class FakeDialogs : IFileDialogService
{
    public string? FileToPick { get; set; }
    public string? FolderToPick { get; set; }
    public string? SaveFileToPick { get; set; }
    public bool ConfirmAnswer { get; set; } = true;
    public bool? LastDefaultYes { get; private set; }
    public SaveChoice SaveChoiceAnswer { get; set; } = SaveChoice.Cancel;
    public Queue<SaveChoice> SaveChoiceQueue { get; } = new();
    public List<string> Confirms { get; } = [];
    public List<string> Messages { get; } = [];
    public List<string> Revealed { get; } = [];
    public List<string> InitialDirectories { get; } = [];

    public string? PickFile(string initialDirectory, string title)
    {
        InitialDirectories.Add(initialDirectory);
        return FileToPick;
    }

    public string? PickSaveFile(string initialDirectory, string fileName, string title)
    {
        InitialDirectories.Add(initialDirectory);
        return SaveFileToPick;
    }

    public string? PickFolder(string initialDirectory, string title)
    {
        InitialDirectories.Add(initialDirectory);
        return FolderToPick;
    }

    public bool Confirm(string title, string message, bool defaultYes = true)
    {
        LastDefaultYes = defaultYes;
        Confirms.Add(title + "|" + message);
        return ConfirmAnswer;
    }

    public SaveChoice AskSaveDiscardCancel(string title, string message)
        => SaveChoiceQueue.Count > 0 ? SaveChoiceQueue.Dequeue() : SaveChoiceAnswer;

    public void ShowMessage(string title, string message) => Messages.Add(title + "|" + message);

    public void RevealInExplorer(string path) => Revealed.Add(path);
}
