---
name: deployment
description: Publishing and runtime paths for ItrqTool. The publish.ps1-driven release flow, the canonical dotnet publish configuration flags and why each is set (framework-dependent single-file win-x64, PublishReadyToRun, embedded PDB, PublishTrimmed disabled, the NETSDK1176 compression/self-contained constraint), the publish output layout, the end-user README.html with its task library (publish-assets/README.html, ReadmeTaskLibraryTests drift guard), and the deployed-install runtime paths (AppContext.BaseDirectory, working-data and logs directories). Load when publishing a release, editing publish.ps1, or reasoning about deployed-install file locations.
---

# Deployment — publishing & runtime paths

The application is published as a framework-dependent, single-file executable for
win-x64. Target machines must have Microsoft.WindowsDesktop.App 10.0.x installed
(verified on all intended deployment machines).

## Publish configuration

- Target framework: net10.0-windows
- Runtime identifier: win-x64
- Self-contained: false (framework-dependent)
- PublishSingleFile: true
- EnableCompressionInSingleFile: false (compression requires self-contained; not
  supported for framework-dependent single-file builds — **NETSDK1176**)
- PublishReadyToRun: true
- DebugType: embedded (PDB embedded in the single-file exe)
- PublishTrimmed: false (trimming disabled — WPF, Scrutor reflection scanning,
  System.Text.Json reflection, and CommunityToolkit.Mvvm source generators are
  not safe to trim)

## Publish output layout (under `publish/` at the repo root)

```
publish/
  ItrqTool.exe          single-file, PDB embedded
  appsettings.json
  schemas/              8 structure schemas (*.structure.json, one per supported sheet version:
                        clq/rlq/gd/rlq-ed × v01/v02)
  configs/              29 configs (*.json): 12 structure files (clq/rlq/rlq-ed/gd/gcl × v01/v02, rle-v01,
                        isa-v01), 4 consistency rule files (rlq/gd × v01/v02),
                        6 legacy validation configs (read by CLQ/RLQ/GD inject only),
                        4 inject (clq/gd/rlq/rlq-ed), 2 ED column maps, 1 feedback-checklist assembler
  workflows/            empty — workflows are supplied manually post-deploy (wiped by publish.ps1)
  README.html           end-user read me + task library, copied from publish-assets/README.html
```

## README.html (end-user read me and task library)

The shipped read me is a checked-in, self-contained page: `publish-assets/README.html` (inline CSS/JS,
no external resources, works from `file://`). Both publish scripts copy it into the output and fail if it
is missing; they no longer generate a `README.txt`. It covers requirements, getting started, the workflow
file format (`hierarchicalPath` + `name`, `taskId.outputKey` references, path resolution), the diff
layout files, the in-app editor, working folders and logs, and the **task library**.

The library is ONE JSON block, `<script type="application/json" id="task-library">`, with an entry per
end-user task type (`type`, `family` ∈ Files/Diff/Validation/Reporting/Inject, `title`, `summary`,
`suggestedId`, `inputs[]`/`outputs[]` {`key`, `description`, `example`}, `parameters[]` {`key`,
`required`, `description`, `example`}, `configs[]` shipped config file names, and, where needed, `files[]`
{`parameters`, `title`, `notes`, `json`}). `NoOp` is deliberately not listed.

All copyable JSON sits in ONE slide-in side panel (`#json-panel`), opened by a card's **Show JSON** button:
- **Task JSON**: the workflow node from `skeletonOf` (id, type, inputs, outputs, required parameters; the
  optional ones are added by the panel's "Include optional parameters" checkbox).
- **Files you supply**: `files[]`, an example of every JSON file the task reads that does not ship in
  `configs/` (the GD/RLQ/CLQ `allowedEmptyAnswersFullFilename` list, the CLQ/RLQ/GD diff layouts).

Wide windows (>= 1160 px) move the page content left for the panel; narrower ones are overlaid.

**Drift guard:** `tests/ItrqTool.Integration.Tests/PublishAssets/ReadmeTaskLibraryTests.cs` fails when a
registered `IWorkflowTask` (other than NoOp) has no entry, an entry is incomplete, an entry's input/output
keys differ from a committed `workflows/*.json` node of that type (FeedbackChecklistAssembler inputs are
free-form) or a used parameter is undocumented, a named `configs/` file is missing, a skeleton (with or without the
optional parameters) fails `JsonWorkflowLoader.Check`, a `*FullFilename` JSON parameter without a shipped
config has no `files[]` entry, or a `files[]` example is rejected by the app's own config class (a new file
kind needs its own case in that test). Its `Skeleton` helper mirrors `skeletonOf`; change both together. A new or
changed task type therefore needs its library entry updated in the same change.

`templates/` is **removed** from the publish output even if the csproj copied it into
the build output — it is an authoring-time artifact (the proprietary auditor template
file) and must not ship to end users.

The `publish/` directory is .gitignore'd. After publishing, the contents of that
directory are zipped and handed to the user. The user extracts the zip anywhere
they have write access and runs the exe directly — no installer, no admin rights.

## publish.ps1

Publishing is driven by `publish.ps1` at the repo root, which invokes
`dotnet publish` with the canonical flags, stages `appsettings.json` alongside the
exe, **performs a fail-loud verification that all `schemas/*.structure.json` and
`configs/*.json` assets are present in the publish output** (a missing asset throws
immediately rather than surfacing as a runtime error), wipes the published
`workflows/` directory clean (developer-side workflow JSONs are reference-only and
never ship to end users), removes `templates/` from the publish output, and copies
`publish-assets/README.html` (see above) for end users. `publish_multifile.ps1` does the same for its
multi-file layout under `publish-multifile/`. **Never invoke `dotnet publish`
manually for a release build; always go through `publish.ps1`** so the output is
reproducible.

## Runtime paths on a deployed install

- `AppContext.BaseDirectory` resolves to the directory containing `ItrqTool.exe`.
  This is where the app looks for `appsettings.json` and the `workflows/`
  subdirectory.
- Working data and logs live under the paths configured in `appsettings.json`
  (defaults: `%USERPROFILE%\Documents\ItrqTool` and
  `%USERPROFILE%\Documents\ItrqTool\logs`). These persist across app installs and
  upgrades.
