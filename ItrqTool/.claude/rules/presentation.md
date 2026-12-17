---
paths:
  - "src/ItrqTool.Presentation/**"
---

# Presentation layer: WPF/MVVM conventions, logging and the DI composition root.

Moved from CLAUDE.md; loads when Claude reads or edits a matching file. The hard constraints in CLAUDE.md (non-negotiable rules, input posture, VCP) apply here too.

## Presentation layer conventions

WPF on .NET 10 (`net10.0-windows`), MVVM via CommunityToolkit.Mvvm source generators
(`[ObservableProperty]`, `[RelayCommand]`). ViewModels in
`ItrqTool.Presentation/ViewModels/`, Views (XAML) in `ItrqTool.Presentation/Views/`.

UI-model surrogate records in `src/ItrqTool.Presentation/UIModels/` (authoritative for
signatures) keep Domain types off the bindable surface (non-negotiable rule 5):
`WorkflowListItem`, `WorkflowGroupItem`, `WorkflowLoadFailureItem`, `TaskRowItem` +
`TaskRowStatus`, `TaskParameterItem`, `LogEntry`. None may leak a Domain type onto a
bindable surface.

The in-app JSON editor (workflow + config files; config files get a syntax check only) is
documented in the `json-editor` skill. The shell/navigation pattern, `WorkflowRunViewModel` and
`WorkflowListViewModel` behaviour are documented in the `presentation-conventions` skill — force-load it by name when working
on any view model, XAML view, UI-model record, or navigation.

## Logging

Microsoft.Extensions.Logging is the standard logging API throughout the app — every
layer logs through `ILogger<T>`. The composition root registers two providers:

- **UiLogSinkProvider** (`ItrqTool.Presentation.Logging`) — the run-view log panel; cleared for each workflow run.
- **Serilog** (`Presentation`) — a rolling daily file for crash/postmortem forensics; never cleared.

Both receive every log event MEL dispatches. Minimum level: Information (Debug and Trace are suppressed).
File location, output template and retention: `presentation-conventions` skill.

Tasks SHOULD inject `ILogger<TTask>` and use it for diagnostic progress messages
(Information for normal steps, Warning for recoverable issues, Error for failures).
`TaskResult.Messages` SHOULD be reserved for curated outcome summaries shown in the
result panel after the task completes — typically 1–3 messages.

## DI registration (composition root in `ItrqTool.Presentation`)

`AddItrqToolServices(this IServiceCollection, string workflowsDirectoryPath, string workflowDataRoot)` in
`src/ItrqTool.Presentation/CompositionRoot.cs` is the **single source of truth for the production object
graph** — never duplicate registrations elsewhere. `App.OnStartup` and the integration tests both call it;
`App.OnStartup` configures `Log.Logger` (Serilog) BEFORE the call.

Every `IWorkflowTask` is registered by a Scrutor scan (transient — no manual registration); everything else
(writers, loader, structure gate, registry, view models) is registered there explicitly, almost all as singletons.

`IWorkflowTaskMarker` (`ItrqTool.Tasks`, no members) is only Scrutor's assembly anchor.
