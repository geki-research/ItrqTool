---
name: presentation-conventions
description: WPF/MVVM Presentation-layer reference for ItrqTool. The framework/pattern conventions (WPF on .NET 10, CommunityToolkit.Mvvm source generators, ViewModels/ and Views/ locations), the UI-model surrogate records (WorkflowListItem, WorkflowGroupItem, WorkflowLoadFailureItem, TaskRowItem/TaskRowStatus, TaskParameterItem, LogEntry) that keep Domain types off the bindable surface (rule 5), WorkflowRunViewModel responsibilities (TaskRowItem per-row status derivation, RunTaskCommand, SelectedTask configuration-viewer, result-display-to-log translation, RunButtonLabel/BackCommand/OpenWorkingFolderCommand behaviour), the AddItrqToolServices composition-root entry point, the event-based shell/navigation pattern (ShellViewModel/CurrentViewModel/MainWindow DataTemplates), WorkflowListViewModel load-failure banner behaviour, workflow Group derivation from hierarchicalPath and the TreeView leaf label, the logging providers (UI log sink lifetime, Serilog file location, template, retention), the Parameters-tab Edit / Open folder buttons, the unexpected-error handler, the IFileDialogService seam, and how the JSON editor hooks in (details in the json-editor skill). Load when working on any view model, XAML view, UI-model record, navigation, logging, workflow grouping in the list, or the run-view log/result display.
---

# Presentation layer conventions

- Framework: WPF on .NET 10. Target `net10.0-windows`.
- Pattern: MVVM using CommunityToolkit.Mvvm source generators.
- Use `[ObservableProperty]` for bindable properties. Use `[RelayCommand]` for commands.
- ViewModels are in `ItrqTool.Presentation/ViewModels/`.
- Views (XAML) are in `ItrqTool.Presentation/Views/`.

**UI model records** (never expose domain types to the view layer — non-negotiable
rule 5). These bindable surrogate types live in `src/ItrqTool.Presentation/UIModels/`
(authoritative for signatures): `WorkflowListItem`, `WorkflowGroupItem`,
`WorkflowLoadFailureItem`, `TaskRowItem` + `TaskRowStatus`, `TaskParameterItem`,
`LogEntry`. Read the source for fields; the load-bearing rule is that none of these
leak a Domain type onto a bindable surface.

**WorkflowRunViewModel responsibilities:**

`WorkflowRunViewModel` owns the `WorkflowSession` lifecycle for one selected workflow.
On `InitializeFor(definition)`, it asks the `WorkflowSessionFactory` for a session, then
projects the session's topological order into the bindable `Tasks` collection (one
`TaskRowItem` per node).

Each `TaskRowItem` reflects a per-row status derived from the session:
- `i < session.CurrentIndex` → `Completed`
- `i == session.CurrentIndex`, Status = Running → `Running`
- `i == session.CurrentIndex`, Status = Failed → `Failed`
- `i == session.CurrentIndex`, Status = ReadyToRun/AwaitingReview → `Ready`
- `i > session.CurrentIndex` → `Pending`

The row shows a status glyph, the status word, the task id and the duration. Glyph and word share one colour
(`TaskRowGlyphConverter`, `TaskRowColorConverter`; both take the whole row):

| State | Glyph | Colour |
|---|---|---|
| Pending | ○ | grey `#6E6E6E` |
| Ready | ▶ | blue `#1565C0` |
| Running | ⏳ | blue `#1565C0` |
| Completed | ✔ | green `#2E7D32` |
| Completed + `HasWarnings` | ⚠ | amber `#9A5B00` (tooltip points to the log) |
| Failed | ✖ | red `#C53030` |

The glyphs need the font `Segoe UI Symbol`; plain `Segoe UI` lacks most of them. `HasWarnings` = the task succeeded
and reported a message above Info. Validation findings do not count: validators report their finding count as Info,
so a validation with findings shows ✔ (user decision, 2026-12-22 — the glyph says how the task ran).

`RunTaskCommand` marks the row `Running` and lets the window repaint once (`LetWindowRepaintAsync`: tasks run on
the UI thread, which blocks until they finish), awaits `session.RunCurrentTaskAsync(CancellationToken.None)`, then marks
the just-run row `Completed` or `Failed` with its formatted duration, appends the task's
result messages to the live log (see "Result display" below), sets `SelectedTask` to that
row, and re-syncs the remaining row statuses and the run button from the new session state.

`SelectedTask` is two-way bound to the task ListBox's SelectedItem. Selecting a row drives
a **configuration viewer**, not a result panel: `SelectedTaskDisplayName` and
`SelectedTaskParameters` (the node's static workflow-JSON parameters, projected as
`TaskParameterItem` rows) are populated from the selected node. There is no per-row
historical-result view. After each run step the row is deselected and reselected, so the
parameter rows are rebuilt from disk state.

Each parameter value is resolved like `ConfigPathResolver` (`Application/Editing/PathReference`,
relative → `AppContext.BaseDirectory`) when the row is built:
- **Open folder** (`OpenParameterFolderCommand`, via `IFileDialogService.RevealInExplorer`): an
  existing file opens its folder with the file selected, an existing folder opens; otherwise the
  button is disabled and `OpenFolderToolTip` says "Not a path" / "Not found: …"
  (`FolderTarget`, `CanOpenFolder`).
- **Edit** (`EditParameterFileCommand`): only for an existing `.json` (`CanEdit`, `ResolvedPath`);
  opens it in the JSON editor as a config tab named after the parameter.

The header's **Edit workflow file** opens `WorkflowDefinition.SourceFilePath` in the editor; when
the editor saves that file a banner (`WorkflowChangedBanner` / `HasWorkflowChangedBanner`) says to
go back to the list to load it — the running session keeps its definition.

**Result display.** Task results are not shown in a dedicated bindable result panel. On
completion, `WorkflowRunViewModel` keeps the Domain `TaskResult` private and translates its
messages into `LogEntry` rows (mapping `MessageSeverity` → log level) via a private
`AppendResultToLog`, pushing them into the shared `IUiLogSink`; the live log panel binds to
`LogSink.Entries`. This translation is the boundary that keeps Domain `TaskResult` /
`MessageSeverity` off the bindable surface (rule 5). `CopyLogCommand` copies the current log
to the clipboard.

**Logging providers.** Both receive every event `Microsoft.Extensions.Logging` dispatches (minimum level
Information, so Debug and Trace are suppressed):
- `UiLogSinkProvider` (`Logging/`) feeds the in-memory `UiLogSink`. It is cleared on every
  `WorkflowRunViewModel.InitializeFor`, so each workflow run starts with a fresh in-app log.
- Serilog writes a rolling daily file under `%USERPROFILE%\Documents\ItrqTool\logs` by default, configurable via
  `ItrqTool:LogsDirectory` in appsettings.json. It is for crash/postmortem forensics and is NOT cleared: it
  accumulates over the day, rolls at midnight, and 14 days of files are retained. Output template (`App.xaml.cs`):

```
{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}
```

`RunButtonLabel` mirrors `session.Status`:
- `ReadyToRun` → `"Run first task"`
- `AwaitingReview` → `"Run next task"`
- `Running` → `"Running…"`
- `Completed` → `"Workflow completed"`
- `Failed` → `"Workflow failed"`

Empty workflows (no tasks): `RunButtonLabel = "No tasks to run"`, `CanRun = false`.

**While a task runs** (`IsTaskRunning`; tested with real window messages in `RunWindowInputTests`). Tasks run on the UI
thread, so clicks and keys made meanwhile wait in the message queue and arrive when the task is over.
- `IsTaskRunning` is true from the click on Run until the result is drawn and that waiting input has been handled
  (`Dispatcher.Yield(ContextIdle)`: WPF empties the input queue before it runs something of that priority). A `finally`
  resets it, so an unexpected error cannot lock the window.
- `MainWindow.OnPreviewMouseDown` / `OnPreviewKeyDown` discard clicks and keys while it is true, and a repeated Enter
  (key held down: the flag in the key message, not `KeyEventArgs.IsRepeat`) always. Alt+F4 passes and is treated like the
  close button. The JSON editor window is not affected.
- Run becomes available after that, at the earliest 500 ms after the click (`DoubleClickTime`): the second click of a
  double click on a very fast task must not start the next one.
- Back, Open working folder, Edit workflow file and the parameter buttons are disabled (`IsIdle`).
- `MainWindow.OnClosing`: a task is working (`RunningTaskName` set) → asks, default No; the task is over but the window
  has not caught up, or the close message waited 500 ms or longer (the window was frozen) → the close click is discarded;
  otherwise only the editor's question about unsaved tabs.

`OpenWorkingFolderCommand` launches the workflow's working directory in Windows Explorer
(via `explorer.exe <path>`). It is enabled iff a session has been initialized (`_session
is not null`) and no task runs. If the directory does not yet exist on disk (no task has run, so the lazy
wipe-or-create hasn't fired), the command creates it before launching Explorer — opening
an empty folder is a reasonable affordance and lets the user drop files there manually
before a task that consumes them. Explorer launch failures are caught and swallowed
non-fatally.

The DI registrations are extracted into static methods in `ItrqTool.Presentation`:

```
AddItrqToolServices(this IServiceCollection services,
                    string workflowsDirectoryPath,
                    string workflowDataRoot)
```

App.OnStartup gets the folders from `StartupSettings.Load` (reads appsettings.json, expands environment
variables, creates the data folder), configures `Log.Logger` (Serilog), and
calls `AddItrqToolServices`. A mistake in the file or a folder that can't be created is a `StartupException`: its message
is shown and the app ends. So does a main window that can't be created (it would leave an invisible process). Integration tests also call AddItrqToolServices with
a per-test temp workflows directory and a per-test workflowDataRoot.
Treat `AddItrqToolServices` as the single source of truth for the production object
graph — never duplicate registrations elsewhere.

**Navigation and shell:**

The application uses a shell pattern. `ShellViewModel` is registered as a singleton and
is the DataContext of `MainWindow`. It exposes a single bindable property `CurrentViewModel`
(typed as `ObservableObject`). `MainWindow.xaml` hosts a `ContentControl` bound to
`CurrentViewModel`, with `<DataTemplate>`s in `<Window.Resources>` mapping each child VM
type to its `UserControl`.

Navigation is event-based. `WorkflowListViewModel` raises `WorkflowSelected(WorkflowDefinition)`;
`WorkflowRunViewModel` raises `BackRequested()`. `ShellViewModel` subscribes to both in its
constructor and updates `CurrentViewModel` accordingly. No messenger or navigation service.

On entering the list view, the shell calls `WorkflowListViewModel.Load()` so the list
reflects the current state of disk. On entering the run view, the shell calls
`WorkflowRunViewModel.InitializeFor(definition)`.

**WorkflowListViewModel** exposes loaded workflows AND load failures from
`IWorkflowLoader.LoadAll()`. Failures are projected into bindable
`WorkflowLoadFailureItem` records (file name only, error message verbatim from
`WorkflowLoadFailure.ErrorMessage`). The list view shows a banner above the workflow
list whenever `Failures.Count > 0`, or when the workflows folder can't be read: then the list is empty and
`FailureSummary` names the folder (`HasFailureDetails` = false hides **Details**). The banner is collapsible via `ShowFailureDetails`
(toggled by `ToggleFailureDetailsCommand`). `ShowFailureDetails` resets to false on
every `Load()` call. Each failure row has an **Edit** button (`WorkflowLoadFailureItem.FilePath`);
the bottom bar has **Edit workflow file** next to **Open**. When the JSON editor saves a known
workflow file, or any `.json` directly in the workflows folder, the list reloads and reselects the
previous identity; `WorkflowListView.xaml.cs` mirrors a view-model selection into the tree. A double click opens the
workflow under the mouse only, not the selected one when it was on the scroll bar.

**Grouping in the tree.** `JsonWorkflowLoader` derives `Group` from `hierarchicalPath` when the JSON `"group"`
field is absent or `null`:
- path contains `:` → derived Group = **full path** (all segments form the group hierarchy).
  Example: path `"A:B"` → Group `"A:B"` → TreeView renders A → B → leaf.
- path has no `:` → derived Group = `null` (workflow appears under "Ungrouped").
- An explicit `"group"` field always wins; derivation is skipped.

The TreeView leaf label is `WorkflowDefinition.Name`, falling back to `hierarchicalPath.Split(':').Last()` if
`Name` is blank.

`SelectCurrentCommand` takes `object?` (the tree's SelectedItem can be a `WorkflowGroupItem`, e.g. after a
reload); a typed command would throw and end the application. Only a `WorkflowListItem` is opened.

**Services and errors.** `IFileDialogService` (`Services/`) wraps dialogs, message boxes and Explorer
so view models stay testable (`FakeDialogs` in the integration tests). `UnexpectedErrorHandler`
(attached in `App.OnStartup`) logs an unhandled UI-thread exception, shows it with the log folder and
marks it handled; background-thread and unobserved-task exceptions are only logged. `App` uses
`ShutdownMode.OnMainWindowClose`; `MainWindow.OnClosing` asks about a running task, then the JSON editor about unsaved tabs.
The editor itself (window, tabs, checks, entry points) is documented in the `json-editor` skill.
