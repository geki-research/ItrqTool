using System.IO;
using System.Text;
using FluentAssertions;
using NSubstitute;
using Xunit;
using ItrqTool.Application.Editing;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Integration.Tests;

/// <summary>A surface over the tab's text, so Apply behaves like the TextBox (and the tab sees the new text).</summary>
internal sealed class FakeSurface(JsonEditorTabViewModel tab) : IEditorSurface
{
    public (int Start, int Length) Selection { get; set; }
    public List<TextEdit> Edits { get; } = [];
    public List<int> GoTos { get; } = [];

    public (int Start, int Length) GetSelection() => Selection;

    public void Apply(TextEdit edit)
    {
        Edits.Add(edit);
        tab.Text = edit.ApplyTo(tab.Text);
    }

    public void GoTo(int offset) => GoTos.Add(offset);
}

/// <summary>Never runs a requested check by itself (tests call CheckNow).</summary>
internal sealed class ManualScheduler : ICheckScheduler
{
    public int Requests { get; private set; }

    public void Request(Action check) => Requests++;
}

public sealed class JsonEditorViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-editor-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly IWorkflowLoader _loader = Substitute.For<IWorkflowLoader>();

    public JsonEditorViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private JsonEditorViewModel MakeEditor(Func<ICheckScheduler>? scheduler = null) =>
        new(new TextFileStore(), _loader, _dialogs, _dir, scheduler);

    private string Create(string name, string content, bool bom = false)
    {
        var path = Path.Combine(_dir, name);
        var body = new UTF8Encoding(false).GetBytes(content);
        File.WriteAllBytes(path, bom ? [0xEF, 0xBB, 0xBF, .. body] : body);
        return path;
    }

    private const string ValidConfig = "{\"sheetName\": \"Control Level Questions\", \"allowedAnswers\": [1, 2, 3]}";

    // Strict syntax allows a repeated property name; the editor reports it as a check problem.
    private const string DuplicateConfig = "{\"sheetName\": \"A\", \"sheetName\": \"B\"}";

    private const string FromParameter = JsonEditorTabViewModel.SyntaxOnlyLabel + " (opened from parameter configurationFullFilename)";

    [Fact]
    public void Open_AddsAndSelectsATab_WithLoadedText_NotDirty()
    {
        var path = Create("a.json", "{\n  \"x\": 1\n}\n");
        var editor = MakeEditor();

        var tab = editor.Open(path, EditorFileRole.Config, null);

        editor.Tabs.Should().ContainSingle().Which.Should().BeSameAs(tab);
        editor.SelectedTab.Should().BeSameAs(tab);
        tab!.Text.Should().Be("{\r\n  \"x\": 1\r\n}\r\n");
        tab.IsDirty.Should().BeFalse();
        tab.Header.Should().Be("a.json");
        editor.WindowTitle.Should().Be("JSON editor \u2014 a.json");
        tab.CheckedAs.Should().Be(JsonEditorTabViewModel.SyntaxOnlyLabel);
    }

    [Fact]
    public void Open_SameFileAgain_SelectsTheExistingTab_IgnoringCase()
    {
        var a = Create("a.json", "{}");
        var b = Create("b.json", "{}");
        var editor = MakeEditor();
        var first = editor.Open(a, EditorFileRole.Config, null);
        editor.Open(b, EditorFileRole.Config, null);

        var again = editor.Open(a.ToUpperInvariant(), EditorFileRole.Config, null);

        again.Should().BeSameAs(first);
        editor.Tabs.Should().HaveCount(2);
        editor.SelectedTab.Should().BeSameAs(first);
    }

    [Fact]
    public void Open_UnreadableFile_ShowsAMessage_AndAddsNoTab()
    {
        var editor = MakeEditor();

        editor.Open(Path.Combine(_dir, "missing.json"), EditorFileRole.Config, null).Should().BeNull();

        editor.Tabs.Should().BeEmpty();
        _dialogs.Messages.Should().ContainSingle().Which.Should().Contain("does not exist");
    }

    [Fact]
    public void Editing_SetsDirty_AndTypingBackClearsIt()
    {
        var path = Create("a.json", "{}");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;

        tab.Text = "{ }";
        tab.IsDirty.Should().BeTrue();
        tab.Header.Should().Be("a.json*");

        tab.Text = "{}";
        tab.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void TextChange_RequestsADebouncedCheck_AndCheckNowUpdatesTheState()
    {
        var path = Create("a.json", "{}");
        var scheduler = new ManualScheduler();
        var tab = MakeEditor(() => scheduler).Open(path, EditorFileRole.Config, null)!;
        var before = scheduler.Requests;

        tab.Text = "{,}";

        scheduler.Requests.Should().Be(before + 1);
        tab.IsSyntaxError.Should().BeFalse(because: "the check has not run yet");
        tab.CheckNow();
        tab.IsSyntaxError.Should().BeTrue();
        tab.CheckSummary.Should().StartWith("Syntax error at line 1, column 2");
    }

    [Fact]
    public void Save_IsBlockedBySyntaxError_AndWritesNothing()
    {
        var path = Create("a.json", "{}");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        tab.Text = "{ \"a\": 1, }";

        tab.TrySave().Should().BeFalse();

        File.ReadAllText(path).Should().Be("{}");
        _dialogs.Messages.Should().ContainSingle().Which.Should().Contain("Save blocked");
        _dialogs.Confirms.Should().BeEmpty();
        tab.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void Save_WithACheckProblem_AsksSaveAnyway_Declined()
    {
        var path = Create("config.json", ValidConfig);
        var tab = MakeEditor().Open(path, EditorFileRole.Config, "configurationFullFilename")!;
        tab.CheckedAs.Should().Be(FromParameter);
        tab.IsCheckProblem.Should().BeFalse(because: tab.CheckSummary);
        tab.Text = DuplicateConfig;
        _dialogs.ConfirmAnswer = false;

        tab.TrySave().Should().BeFalse();

        tab.IsCheckProblem.Should().BeTrue();
        tab.CanGoToProblem.Should().BeTrue();
        _dialogs.Confirms.Should().ContainSingle().Which.Should().Contain("Save anyway?").And.Contain("$['sheetName']");
        File.ReadAllText(path).Should().Be(ValidConfig);
    }

    [Fact]
    public void Save_WithACheckProblem_Accepted_Saves_AndRaisesFileSaved()
    {
        var path = Create("config.json", ValidConfig);
        var editor = MakeEditor();
        var saved = new List<string>();
        editor.FileSaved += saved.Add;
        var tab = editor.Open(path, EditorFileRole.Config, "configurationFullFilename")!;
        tab.Text = DuplicateConfig;

        tab.TrySave().Should().BeTrue();

        File.ReadAllText(path).Should().Be(DuplicateConfig);
        saved.Should().Equal(path);
        tab.IsDirty.Should().BeFalse();
        tab.StatusMessage.Should().Be("Saved.");
    }

    [Fact]
    public void WorkflowRole_DuplicateProperty_IsACheckProblem_WhenTheLoaderAccepts()
    {
        var path = Create("wf.json", """{"hierarchicalPath": "a", "name": "b", "name": "c", "tasks": []}""");
        _loader.Check(Arg.Any<string>(), path).Returns((string?)null);

        var tab = MakeEditor().Open(path, EditorFileRole.Workflow, null)!;

        tab.IsCheckProblem.Should().BeTrue();
        tab.CheckSummary.Should().StartWith("$['name']: the property \"name\" occurs more than once");
    }

    [Fact]
    public void Save_WorkflowRole_UsesTheLoaderCheck()
    {
        var path = Create("wf.json", """{"hierarchicalPath": "a", "name": "b", "tasks": []}""");
        _loader.Check(Arg.Any<string>(), path).Returns("Workflow 'tasks' is required.");
        var tab = MakeEditor().Open(path, EditorFileRole.Workflow, null)!;
        _dialogs.ConfirmAnswer = false;

        tab.CheckedAs.Should().Be(JsonEditorTabViewModel.WorkflowCheckLabel);
        tab.IsCheckProblem.Should().BeTrue();
        tab.Text += " ";
        tab.TrySave().Should().BeFalse();

        _dialogs.Confirms.Should().ContainSingle().Which.Should().Contain("Workflow 'tasks' is required.");
    }

    [Fact]
    public void Save_KeepsBomAndCrLf()
    {
        var path = Create("a.json", "{\r\n  \"a\": 1\r\n}\r\n", bom: true);
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;

        tab.Text = tab.Text.Replace("1", "2");
        tab.TrySave().Should().BeTrue();

        var bytes = File.ReadAllBytes(path);
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Should().Be("{\r\n  \"a\": 2\r\n}\r\n");
    }

    [Fact]
    public void Save_AfterAnExternalChange_AsksBeforeOverwriting()
    {
        var path = Create("a.json", "{}");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        File.WriteAllText(path, "{\"external\": 1}");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(10));
        tab.Text = "{ }";

        _dialogs.ConfirmAnswer = false;
        tab.TrySave().Should().BeFalse();
        File.ReadAllText(path).Should().Be("{\"external\": 1}");
        _dialogs.Confirms.Should().ContainSingle().Which.Should().Contain("changed on disk");

        _dialogs.ConfirmAnswer = true;
        tab.TrySave().Should().BeTrue();
        File.ReadAllText(path).Should().Be("{ }");
    }

    [Fact]
    public void Save_FailureIsReported()
    {
        var path = Create("a.json", "{}");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        tab.Text = "[]";
        File.Delete(path);
        Directory.CreateDirectory(path); // a folder where the file was: the replace fails

        _dialogs.ConfirmAnswer = true;
        tab.TrySave().Should().BeFalse();

        _dialogs.Messages.Should().ContainSingle().Which.Should().StartWith("Save failed");
        tab.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void Revert_ReloadsFromDisk_AfterConfirmation()
    {
        var path = Create("a.json", "{}");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        tab.Text = "{ \"changed\": true }";

        _dialogs.ConfirmAnswer = false;
        tab.RevertCommand.Execute(null);
        tab.Text.Should().Be("{ \"changed\": true }");

        _dialogs.ConfirmAnswer = true;
        tab.RevertCommand.Execute(null);
        tab.Text.Should().Be("{}");
        tab.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void InsertFilePath_AppliesAnEscapedEdit_ThroughTheSurface_AndUndoIsTheSurfacesJob()
    {
        var path = Create("a.json", "{ \"baseFolder\": \"\" }");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        var surface = new FakeSurface(tab) { Selection = (tab.Text.IndexOf("\"\"", StringComparison.Ordinal) + 1, 0) };
        tab.AttachSurface(surface);
        _dialogs.FileToPick = @"C:\data\in put\f.json";

        tab.InsertFilePathCommand.Execute(null);

        surface.Edits.Should().ContainSingle();
        tab.Text.Should().Be("{ \"baseFolder\": \"C:\\\\data\\\\in put\\\\f.json\" }");
        tab.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void InsertFolderPath_Cancelled_ChangesNothing()
    {
        var path = Create("a.json", "{}");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        var surface = new FakeSurface(tab);
        tab.AttachSurface(surface);
        _dialogs.FolderToPick = null;

        tab.InsertFolderPathCommand.Execute(null);

        surface.Edits.Should().BeEmpty();
        tab.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void InsertPath_StartsInTheFolderOfThePathUnderTheCaret_ElseTheFilesFolder()
    {
        var sub = Path.Combine(_dir, "sub");
        Directory.CreateDirectory(sub);
        var path = Create("a.json", "{ \"p\": \"sub/x.json\" , \"q\": \"zz\" }");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        var surface = new FakeSurface(tab);
        tab.AttachSurface(surface);
        _dialogs.FileToPick = null;

        surface.Selection = (tab.Text.IndexOf("x.json", StringComparison.Ordinal), 0);
        tab.InsertFilePathCommand.Execute(null);
        surface.Selection = (tab.Text.IndexOf("zz", StringComparison.Ordinal), 0);
        tab.InsertFilePathCommand.Execute(null);

        _dialogs.InitialDirectories.Should().Equal(sub, _dir);
    }

    [Fact]
    public void OpenReferenced_OpensAJsonFileInAnotherTab_NamingTheOwningParameter()
    {
        var config = Create("config.json", ValidConfig);
        var workflow = Create("wf.json", $"{{ \"parameters\": {{ \"configurationFullFilename\": \"{config.Replace("\\", "\\\\")}\" }} }}");
        var editor = MakeEditor();
        var wf = editor.Open(workflow, EditorFileRole.Workflow, null)!;
        wf.AttachSurface(new FakeSurface(wf) { Selection = (wf.Text.IndexOf("config.json", StringComparison.Ordinal), 0) });

        wf.OpenReferencedCommand.Execute(null);

        editor.Tabs.Should().HaveCount(2);
        editor.SelectedTab!.FilePath.Should().Be(config);
        editor.SelectedTab.CheckedAs.Should().Be(FromParameter);

        editor.SelectedTab = wf;
        wf.OpenReferencedCommand.Execute(null);
        editor.Tabs.Should().HaveCount(2, because: "the existing tab is selected");
        editor.SelectedTab.FilePath.Should().Be(config);
    }

    [Fact]
    public void OpenReferenced_RelativePath_IsResolvedAgainstTheBaseDirectory()
    {
        Create("rel.json", "{}");
        var workflow = Create("wf.json", "{ \"p\": \"rel.json\" }");
        var editor = MakeEditor();
        var wf = editor.Open(workflow, EditorFileRole.Workflow, null)!;
        wf.AttachSurface(new FakeSurface(wf) { Selection = (wf.Text.IndexOf("rel.json", StringComparison.Ordinal), 0) });

        wf.OpenReferencedCommand.Execute(null);

        editor.SelectedTab!.FilePath.Should().Be(Path.Combine(_dir, "rel.json"));
    }

    [Fact]
    public void OpenReferenced_OtherFileOrFolder_IsRevealed_MissingTarget_GivesAStatusMessage()
    {
        Create("data.xlsx", "x");
        var workflow = Create("wf.json", "{ \"a\": \"data.xlsx\", \"b\": \".\", \"c\": \"missing.json\", \"d\": 5 }");
        var editor = MakeEditor();
        var wf = editor.Open(workflow, EditorFileRole.Workflow, null)!;
        var surface = new FakeSurface(wf);
        wf.AttachSurface(surface);

        surface.Selection = (wf.Text.IndexOf("data.xlsx", StringComparison.Ordinal), 0);
        wf.OpenReferencedCommand.Execute(null);
        surface.Selection = (wf.Text.IndexOf("\".\"", StringComparison.Ordinal) + 1, 0);
        wf.OpenReferencedCommand.Execute(null);

        _dialogs.Revealed.Should().Equal(Path.Combine(_dir, "data.xlsx"), _dir);
        editor.Tabs.Should().ContainSingle();

        surface.Selection = (wf.Text.IndexOf("missing", StringComparison.Ordinal), 0);
        wf.OpenReferencedCommand.Execute(null);
        wf.StatusMessage.Should().StartWith("Not found:");

        surface.Selection = (wf.Text.IndexOf("\"a\"", StringComparison.Ordinal) + 1, 0);
        wf.OpenReferencedCommand.Execute(null);
        wf.StatusMessage.Should().Contain("caret in a path string");
    }

    [Fact]
    public void GoToProblem_MovesToTheSyntaxErrorOrTheRepeatedProperty()
    {
        var path = Create("config.json", ValidConfig);
        var tab = MakeEditor().Open(path, EditorFileRole.Config, "configurationFullFilename")!;
        var surface = new FakeSurface(tab);
        tab.AttachSurface(surface);

        tab.Text = "{\"a\": 1, \"a\": 2}";
        tab.CheckNow();
        var firstSummary = tab.CheckSummary;
        tab.GoToProblemCommand.Execute(null);
        tab.Text = "{\"a\": 1,}";
        tab.CheckNow();
        tab.GoToProblemCommand.Execute(null);

        surface.GoTos[0].Should().Be("{\"a\": 1, ".Length, because: "the second \"a\" is located: " + firstSummary);
        surface.GoTos[1].Should().Be("{\"a\": 1,".Length, because: "the syntax error is at the closing brace");
    }

    [Fact]
    public void CloseTab_Dirty_AsksSaveDiscardCancel()
    {
        var a = Create("a.json", "{}");
        var editor = MakeEditor();
        var tab = editor.Open(a, EditorFileRole.Config, null)!;
        tab.Text = "[ ]";

        _dialogs.SaveChoiceAnswer = SaveChoice.Cancel;
        tab.CloseCommand.Execute(null);
        editor.Tabs.Should().ContainSingle();

        _dialogs.SaveChoiceAnswer = SaveChoice.Save;
        tab.CloseCommand.Execute(null);
        editor.Tabs.Should().BeEmpty();
        File.ReadAllText(a).Should().Be("[ ]");
        editor.SelectedTab.Should().BeNull();
    }

    [Fact]
    public void CloseTab_Discard_DropsTheChanges_AndSelectsANeighbour()
    {
        var a = Create("a.json", "{}");
        var b = Create("b.json", "{}");
        var editor = MakeEditor();
        var first = editor.Open(a, EditorFileRole.Config, null)!;
        var second = editor.Open(b, EditorFileRole.Config, null)!;
        second.Text = "[ ]";
        _dialogs.SaveChoiceAnswer = SaveChoice.Discard;

        editor.CloseSelectedTabCommand.Execute(null);

        editor.Tabs.Should().Equal(first);
        editor.SelectedTab.Should().BeSameAs(first);
        File.ReadAllText(b).Should().Be("{}");
    }

    [Fact]
    public void CloseAll_AsksForEachUnsavedTab_AndStopsOnCancel()
    {
        var a = Create("a.json", "{}");
        var b = Create("b.json", "{}");
        var c = Create("c.json", "{}");
        var editor = MakeEditor();
        var ta = editor.Open(a, EditorFileRole.Config, null)!;
        editor.Open(b, EditorFileRole.Config, null);
        var tc = editor.Open(c, EditorFileRole.Config, null)!;
        ta.Text = "[ ]";
        tc.Text = "[ ]";

        _dialogs.SaveChoiceAnswer = SaveChoice.Cancel;
        editor.TryCloseAll().Should().BeFalse();
        editor.Tabs.Should().HaveCount(3, because: "the first unsaved tab was cancelled");

        _dialogs.SaveChoiceAnswer = SaveChoice.Discard;
        editor.TryCloseAll().Should().BeTrue();
        editor.Tabs.Should().BeEmpty();
    }

    [Fact]
    public void CloseAll_AsksForEveryUnsavedTabFirst_AndSavesNothingWhenOneIsCancelled()
    {
        var a = Create("a.json", "{}");
        var b = Create("b.json", "{}");
        var editor = MakeEditor();
        var ta = editor.Open(a, EditorFileRole.Config, null)!;
        var tb = editor.Open(b, EditorFileRole.Config, null)!;
        ta.Text = "[ ]";
        tb.Text = "[ ]";
        _dialogs.SaveChoiceQueue.Enqueue(SaveChoice.Save);
        _dialogs.SaveChoiceQueue.Enqueue(SaveChoice.Cancel);

        editor.TryCloseAll().Should().BeFalse();

        editor.Tabs.Should().HaveCount(2);
        File.ReadAllText(a).Should().Be("{}");
        File.ReadAllText(b).Should().Be("{}");
    }

    [Fact]
    public void CloseAll_SaveBlockedBySyntaxError_ClosesNothing()
    {
        var a = Create("a.json", "{}");
        var b = Create("b.json", "{}");
        var editor = MakeEditor();
        var ta = editor.Open(a, EditorFileRole.Config, null)!;
        var tb = editor.Open(b, EditorFileRole.Config, null)!;
        ta.Text = "{";
        tb.Text = "[ ]";
        _dialogs.SaveChoiceAnswer = SaveChoice.Save;

        editor.TryCloseAll().Should().BeFalse();

        editor.Tabs.Should().HaveCount(2);
    }

    [Fact]
    public void InsertPath_InAPropertyName_InsertsNothing_AndSaysSo()
    {
        var path = Create("a.json", "{ \"baseFolder\": \"\" }");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        var surface = new FakeSurface(tab) { Selection = (tab.Text.IndexOf("baseFolder", StringComparison.Ordinal) + 3, 0) };
        tab.AttachSurface(surface);
        _dialogs.FileToPick = @"C:\data.json";

        tab.InsertFilePathCommand.Execute(null);

        surface.Edits.Should().BeEmpty();
        tab.IsDirty.Should().BeFalse();
        tab.StatusMessage.Should().Be("Put the caret in a value, not a property name.");
    }

    // ── Save as (ruling JE7) ──────────────────────────────────────────────────

    [Fact]
    public void SaveAs_WritesTheEditsToTheNewFile_TheTabFollows_TheOriginalStaysAsItWas()
    {
        var path = Create("a.json", "{}");
        var editor = MakeEditor();
        var saved = new List<string>();
        editor.FileSaved += saved.Add;
        var tab = editor.Open(path, EditorFileRole.Config, null)!;
        var changed = new List<string?>();
        tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        tab.Text = "{\"a\": 1}";
        var target = Path.Combine(_dir, "b.json");
        _dialogs.SaveFileToPick = target;

        tab.TrySaveAs().Should().BeTrue();

        File.ReadAllText(path).Should().Be("{}");
        File.ReadAllText(target).Should().Be("{\"a\": 1}");
        _dialogs.InitialDirectories.Should().Equal(_dir);
        tab.FilePath.Should().Be(target);
        tab.Header.Should().Be("b.json");
        tab.IsDirty.Should().BeFalse();
        tab.StatusMessage.Should().Be("Saved as b.json.");
        changed.Should().Contain([nameof(tab.FilePath), nameof(tab.FileName), nameof(tab.Header)]);
        editor.WindowTitle.Should().Be("JSON editor — b.json");
        editor.IsOpen(target).Should().BeTrue();
        editor.IsOpen(path).Should().BeFalse();
        saved.Should().Equal(target);
    }

    [Fact]
    public void SaveAs_Cancelled_WritesNothing_AndKeepsTheTab()
    {
        var path = Create("a.json", "{}");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        tab.Text = "{ }";
        _dialogs.SaveFileToPick = null;

        tab.TrySaveAs().Should().BeFalse();

        Directory.GetFiles(_dir).Should().Equal(path);
        tab.FilePath.Should().Be(path);
        tab.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void SaveAs_IsBlockedBySyntaxError_BeforeTheFileDialog()
    {
        var path = Create("a.json", "{}");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        tab.Text = "{ \"a\": 1, }";
        _dialogs.SaveFileToPick = Path.Combine(_dir, "b.json");

        tab.TrySaveAs().Should().BeFalse();

        _dialogs.Messages.Should().ContainSingle().Which.Should().Contain("Save blocked");
        _dialogs.InitialDirectories.Should().BeEmpty(because: "the file dialog is not shown");
        File.Exists(Path.Combine(_dir, "b.json")).Should().BeFalse();
    }

    [Fact]
    public void SaveAs_WithACheckProblem_AsksSaveAnyway_Declined_WritesNothing()
    {
        var path = Create("config.json", ValidConfig);
        var tab = MakeEditor().Open(path, EditorFileRole.Config, "configurationFullFilename")!;
        tab.Text = DuplicateConfig;
        _dialogs.ConfirmAnswer = false;
        _dialogs.SaveFileToPick = Path.Combine(_dir, "b.json");

        tab.TrySaveAs().Should().BeFalse();

        _dialogs.Confirms.Should().ContainSingle().Which.Should().Contain("Save anyway?");
        File.Exists(Path.Combine(_dir, "b.json")).Should().BeFalse();
    }

    [Fact]
    public void SaveAs_ToAFileOpenInAnotherTab_IsRefused()
    {
        var a = Create("a.json", "{}");
        var b = Create("b.json", "{\"b\": 1}");
        var editor = MakeEditor();
        editor.Open(b, EditorFileRole.Config, null);
        var tab = editor.Open(a, EditorFileRole.Config, null)!;
        tab.Text = "{ }";
        _dialogs.SaveFileToPick = b.ToUpperInvariant();

        tab.TrySaveAs().Should().BeFalse();

        File.ReadAllText(b).Should().Be("{\"b\": 1}");
        _dialogs.Messages.Should().ContainSingle().Which.Should().Contain("is open in another tab");
        tab.FilePath.Should().Be(a);
        editor.Tabs.Should().HaveCount(2);
    }

    [Fact]
    public void SaveAs_OverAnExistingFile_ReplacesIt_KeepingTheBomAndCrLfOfTheEditedFile()
    {
        var path = Create("a.json", "{\r\n  \"a\": 1\r\n}\r\n", bom: true);
        var target = Create("b.json", "{\"old\": true}\n");
        var tab = MakeEditor().Open(path, EditorFileRole.Config, null)!;
        tab.Text = tab.Text.Replace("1", "2");
        _dialogs.SaveFileToPick = target;

        tab.TrySaveAs().Should().BeTrue();

        var bytes = File.ReadAllBytes(target);
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Should().Be("{\r\n  \"a\": 2\r\n}\r\n");
        Directory.GetFiles(_dir).Should().HaveCount(2, because: "no temp file is left");
    }

    [Fact]
    public void SaveAs_TheSameFile_SavesInPlace_AndAsksTheChecksOnce()
    {
        var path = Create("config.json", ValidConfig);
        var tab = MakeEditor().Open(path, EditorFileRole.Config, "configurationFullFilename")!;
        tab.Text = DuplicateConfig;
        _dialogs.SaveFileToPick = path.ToUpperInvariant();

        tab.TrySaveAs().Should().BeTrue();

        File.ReadAllText(path).Should().Be(DuplicateConfig);
        _dialogs.Confirms.Should().ContainSingle();
        tab.FilePath.Should().Be(path);
        tab.StatusMessage.Should().Be("Saved.");
    }

    [Fact]
    public void SaveAs_Workflow_ShowsTheLoadersProblemForTheNewOrTheOriginalFile()
    {
        var path = Create("wf.json", """{"hierarchicalPath": "a", "name": "b", "tasks": []}""");
        var target = Path.Combine(_dir, "copy.json");
        _loader.LoadAll().Returns(new WorkflowLoadResult([],
        [
            new WorkflowLoadFailure(target, "Duplicate workflow identity 'a' / 'b'."),
            new WorkflowLoadFailure(Path.Combine(_dir, "other.json"), "Unrelated."),
        ]));
        var tab = MakeEditor().Open(path, EditorFileRole.Workflow, null)!;
        _dialogs.SaveFileToPick = target;

        tab.TrySaveAs().Should().BeTrue();

        _dialogs.Messages.Should().ContainSingle().Which.Should()
            .Contain("copy.json: Duplicate workflow identity 'a' / 'b'.")
            .And.Contain("each workflow identity is unique")
            .And.NotContain("Unrelated");
    }

    [Fact]
    public void SaveAs_Workflow_WithoutLoadProblems_ShowsNoMessage_AndAConfigNeverAsksTheLoader()
    {
        var wf = Create("wf.json", """{"hierarchicalPath": "a", "name": "b", "tasks": []}""");
        var config = Create("c.json", "{}");
        _loader.LoadAll().Returns(new WorkflowLoadResult([], []));
        var editor = MakeEditor();
        var configTab = editor.Open(config, EditorFileRole.Config, null)!;
        _dialogs.SaveFileToPick = Path.Combine(_dir, "c2.json");
        configTab.TrySaveAs().Should().BeTrue();
        _loader.DidNotReceive().LoadAll();

        var wfTab = editor.Open(wf, EditorFileRole.Workflow, null)!;
        _dialogs.SaveFileToPick = Path.Combine(_dir, "wf2.json");
        wfTab.TrySaveAs().Should().BeTrue();

        _loader.Received(1).LoadAll();
        _dialogs.Messages.Should().BeEmpty();
    }

    [Fact]
    public void ViewModels_ExposeNoDomainTypesOnTheBindableSurface()
    {
        var offenders = new[] { typeof(JsonEditorViewModel), typeof(JsonEditorTabViewModel) }
            .SelectMany(t => t.GetProperties().Select(p => (t, p)))
            .Where(x => x.p.PropertyType.Namespace?.StartsWith("ItrqTool.Domain", StringComparison.Ordinal) == true)
            .Select(x => $"{x.t.Name}.{x.p.Name}");

        offenders.Should().BeEmpty();
    }
}
