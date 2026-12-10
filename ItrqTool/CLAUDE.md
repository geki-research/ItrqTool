# CLAUDE.md — Architectural governance

Read this file fully before writing any code, creating any file, or adding any NuGet package.
This document is the authoritative source of truth for every structural and convention decision
in this codebase. When in doubt, follow what is written here rather than general .NET conventions.

This file holds always-on governance: hard constraints, architecture overview, conventions,
build/test commands, and the test-count baseline. Task-specific reference (per-sheet diff specs,
publishing) lives in on-demand **skills** under `.claude/skills/<name>/SKILL.md` — see
"Per-sheet specifics" below and "Maintaining this file" for the layering rule.

---

## What this application does

A Windows fat client (Windows 10/11) that automates file-processing workflows.
Each workflow is a Directed Acyclic Graph (DAG) of tasks. Each task reads one or more files,
applies task-specific logic, and writes its output to new files. Those output files feed
into subsequent tasks as inputs.

The user selects a workflow, then executes tasks one at a time, reviewing the structured
output of each task before advancing to the next. There is no automated pipeline execution.

---

## Non-negotiable rules

These rules must never be broken, even when breaking them would be locally convenient.

1. **The dependency rule**: dependencies point inward only.
   `Presentation` → `Application` → `Domain` ← `Infrastructure`
   `Tasks` → `Domain` only.
   `Infrastructure` and `Tasks` must never reference each other.
   `Domain` may reference Microsoft.Extensions.Logging.Abstractions only.
   No other external NuGet packages and no project references. The
   Abstractions package is treated as part of the BCL surface area
   for logging.

2. **ClosedXML must not appear in `ItrqTool.Tasks`.**
   Tasks read and write Excel files via `ItrqTool.Domain` interfaces (`IExcelStructureReader`,
   `IExcelTemplateWriter`, …).
   The ClosedXML NuGet package belongs in `ItrqTool.Infrastructure` only.

3. **Tasks must not throw to signal failure.**
   A task signals failure by returning `new TaskResult(Succeeded: false, messages, elapsed)`.
   Exceptions are for truly unexpected errors (null references, IO access denied, etc.),
   not for business-rule failures such as validation errors or missing rows.

4. **The `TaskType` string in a task class must exactly match the `"type"` field in the
   workflow JSON definition.** They are the coupling point. If they diverge, the task will
   not be found at runtime.

5. **Domain types in Presentation — bindable boundary rule.**
   Domain types must NOT appear in the public/bindable surface of view models or in XAML
   binding paths. They MAY flow through Presentation as private implementation details:
   held in private fields, passed between view models during navigation, used during
   conversion to UI types. The bindable boundary is the rule, not the import statement.

6. **Architecture tests must stay green at all times.**
   Run `dotnet test ItrqTool.Architecture.Tests` before considering any task complete.

---

## Application posture: conservative input handling

This application is a QA tool. Surfacing anomalies in input data is the
primary goal; processing efficiency is secondary. The application is
deployed in a chain involving multiple organisational units, each of
whom may return workbooks with structural or content deviations from
the expected template. These deviations are exactly what the user needs
to see — never what the application should silently smooth over.

Every task that consumes a workbook must:

- Validate sheet existence and surface a clear error if a configured
  sheet is missing.
- Validate that expected columns are populated and surface row-level
  anomalies (missing cells, wrong types, out-of-range values) rather
  than coercing to defaults.
- Surface unexpected structural conditions (extra rows in a section
  range, populated cells outside any defined section, blank cells where
  data is required) as warnings or errors in the task's TaskResult.
- When in doubt between "log a warning and continue" and "stop and
  surface", err toward surfacing. A failed task with a precise message
  is more useful than a successful task with quietly wrong output.

Severity gradient by input source:

- **Auditor-supplied templates** (steps 1–2 of the lifecycle): less
  acute but same default posture. Wrong template structure should be
  caught at the first task that touches it.
- **Organisational-unit responses** (steps 3–6): treated as untrusted.
  Validation is the point.

Severity model for input deviations:

- **Error**: workbook deviates from config expectation (declared
  question rows missing or blank, declared structural cells absent).
  The workbook is the untrusted artifact; this is exactly the QA
  finding the application exists to surface.
- **Warning**: config under-specifies workbook (populated rows
  outside any declared section range). The user authored the config;
  the warning prompts them to check whether to extend ranges or
  intentionally exclude content.
- **Lower priority**: silent defaults that flow visibly into reports
  (empty section names → blank in HTML; null DV/CF metadata → "—"
  in display). Already observable in the report; the gain from
  flagging is incremental.

**Detect-everything (diff tasks).** The questionnaire diff tasks are *maximal
change-detectors, not noise-reducers.* Every detected delta is surfaced:
question-text and number changes, the full data-validation rule (type, operator,
and both values), and the full conditional-formatting rule (type, operator, and
both values). Blanket CF additions, wholesale renumbering, operator-only changes,
second-value changes — all are reported. Muting "presentational noise" is
explicitly **not** a goal; CF on List/dropdown cells is compared like any other
(the former List-CF mute has been removed). When a delta is ambiguous, surface it.

This posture is upstream of all task design. New tasks default to
strict validation; relaxations require justification documented
inline.

---

## Version contract permanence (VCP)

Each shipped questionnaire version (vNN — e.g. CLQ-v01/v02, RLQ-v01/v02, GD-v01/v02, RLE-v01, …)
is a special-purpose implementation of ONE concrete worksheet structure. The external auditor is
unconstrained and may change anything between audits; real workbooks built to each shipped structure
exist, so the tool must ALWAYS be able to process every shipped version.

1. A shipped version's observable CONTRACT is frozen permanently — for BOTH capabilities:
   - **Validation**: a vNN-structured worksheet yields exactly that version's findings.
   - **Inject** (previous → current cross-version): a given version-pair (e.g. CLQ v02→v01;
     RLQ/GD v01→v02) yields exactly that pair's read/write/carry-forward outputs.
2. An auditor STRUCTURAL change spawns a NEW version (e.g. v02 → v03) — it NEVER mutates a shipped
   version in place. This is why a cross-year-relevant change duplicate-and-defers to a new versioned
   stack rather than retrofitting an existing one.
3. The IMPLEMENTATION is not frozen — only the contract is. Code that delivers a version's contract
   may be reused, genericized, or refactored for a good reason, but ONLY in a way that preserves every
   affected shipped version's observable behaviour. Each version's exact-set tests are the permanent
   guardrail: a behaviour-preserving refactor keeps them green with the per-project test count
   unchanged. A change that alters what a shipped version does to its worksheet is forbidden.

"Frozen" elsewhere in this document therefore means *stable — do not migrate or churn gratuitously*,
NOT *untouchable*. The one thing frozen forever is each shipped version's behavioural contract.

---

## Solution structure

```
ItrqTool.slnx
├── src/
│   ├── ItrqTool.Domain/              No project references; only M.E.Logging.Abstractions.
│   ├── ItrqTool.Application/         References: ItrqTool.Domain
│   ├── ItrqTool.Infrastructure/      References: ItrqTool.Domain
│   ├── ItrqTool.Tasks/               References: ItrqTool.Domain
│   └── ItrqTool.Presentation/        References: ItrqTool.Application, ItrqTool.Infrastructure,
│                                                 ItrqTool.Tasks (for DI registration only)
└── tests/
    ├── ItrqTool.Architecture.Tests/  References: all src projects, NetArchTest.Rules, FluentAssertions
    ├── ItrqTool.Domain.Tests/        References: ItrqTool.Domain
    ├── ItrqTool.Application.Tests/   References: ItrqTool.Application, ItrqTool.Domain, NSubstitute
    ├── ItrqTool.Infrastructure.Tests/ References: ItrqTool.Infrastructure,
    │                                              ItrqTool.Domain
    ├── ItrqTool.Integration.Tests/   References: ItrqTool.Presentation
    │                                             (and transitively all src projects)
    │                                             TFM: net10.0-windows
    └── ItrqTool.Tasks.Tests/         References: ItrqTool.Tasks, ItrqTool.Domain, NSubstitute,
                                                 ClosedXML (test fixture creation only)
```

Workflow definition files live in a `/workflows` directory at the solution root.
They are copied to the output directory by the Presentation project's `.csproj`.

---

## Technology stack — exact packages

| Concern | Package | Version | Project |
|---|---|---|---|
| Runtime | .NET | 10 | all |
| UI framework | WPF (built-in) | (built-in) | Presentation |
| MVVM | CommunityToolkit.Mvvm | 8.3.2 | Presentation |
| DI container | Microsoft.Extensions.DependencyInjection | 10.0.8 | Presentation |
| DI assembly scanning | Scrutor | 4.2.2 | Presentation |
| Configuration | Microsoft.Extensions.Configuration + Json | 10.0.8 | Presentation |
| Logging (file + UI) | Serilog + Serilog.Sinks.File + Serilog.Extensions.Logging | 4.0.0 / 6.0.0 / 8.0.0 | Presentation |
| Logging factory and DI integration | Microsoft.Extensions.Logging | 10.0.8 | Presentation |
| Logging abstraction | Microsoft.Extensions.Logging.Abstractions | 10.0.8 | Domain, Application, Tasks |
| Excel I/O | ClosedXML | 0.104.2 | Infrastructure only (Tasks.Tests for fixtures) |
| OPC/OOXML packaging (ClosedXML dependency) | System.IO.Packaging | 10.0.7 | Infrastructure (Tasks.Tests for fixtures) |
| OOXML SDK (LibreOffice load sanitization) | DocumentFormat.OpenXml | 3.1.1 | Infrastructure only |
| Testing framework | xUnit | 2.9.2 | all test projects |
| Mocking | NSubstitute | 5.3.0 | Application.Tests, Tasks.Tests |
| Assertions | FluentAssertions | 6.12.2 | all test projects |
| Architecture tests | NetArchTest.Rules | 1.3.2 | Architecture.Tests |

Do not add NuGet packages not listed here without documenting the reason in this file.

---

## Domain model

The **core task contract** every task touches is kept inline here. Set the
`TaskType` string to exactly match the workflow JSON `"type"` (non-negotiable rule 4).

```csharp
// ── Task contract ──────────────────────────────────────────────────────────────

public interface IWorkflowTask
{
    string TaskType { get; }
    Task<TaskResult> ExecuteAsync(TaskExecutionContext context, CancellationToken ct);
}

public record TaskExecutionContext(
    string TaskId,
    IReadOnlyDictionary<string, string> InputPaths,    // logical key → resolved absolute path
    IReadOnlyDictionary<string, string> OutputPaths,   // logical key → resolved absolute path
    ILogger Logger,
    string WorkingDirectory
)
{
    public IReadOnlyDictionary<string, string> Parameters { get; init; }   // static config from workflow JSON node
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

// ── Task result ────────────────────────────────────────────────────────────────

public record TaskResult(
    bool Succeeded,
    IReadOnlyList<TaskMessage> Messages,
    TimeSpan Duration
);

public record TaskMessage(
    MessageSeverity Severity,
    string Text,
    DateTimeOffset Timestamp
);

public enum MessageSeverity { Info, Warning, Error }
```

### Other Domain types — source is authoritative

For every other Domain type, the source under `src/ItrqTool.Domain/` is the
authoritative definition of signatures. Do not maintain a second copy here; read
the file. Index of type family → location:

| Type family | Source file(s) |
|---|---|
| Workflow graph: `WorkflowDefinition` (+ `SourceFilePath`), `TaskNode`, `TaskOutputRef` | `WorkflowDefinition.cs`, `TaskNode.cs`, `TaskOutputRef.cs` |
| Workflow loading: `IWorkflowLoader` (+ `Check(text, path)`), `WorkflowLoadResult`, `WorkflowLoadFailure` | `IWorkflowLoader.cs`, `WorkflowLoadResult.cs`, `WorkflowLoadFailure.cs` |
| Excel I/O (legacy; `ClosedXmlExcelReader` is a throwing stub — see "Excel reading"): `IExcelReader`, `ExcelSheet`, `ExcelCellValue`, `IExcelWriter`, `ExcelWorkbookData`, `ExcelSheetData` | `IExcelReader.cs`, `ExcelSheet.cs`, `ExcelCellValue.cs`, `IExcelWriter.cs` |
| Excel structure metadata (the reader every task uses): `IExcelStructureReader`, `ExcelRowStructure`, `ExcelCellStructure` (text, DV type/formula/operator/formula2, CF operator/type/value/value2, `NativeValue`); `ResolveDefinedNameValues` resolves a named-range List DV source to its backing-cell values | `IExcelStructureReader.cs` |
| Template writing (inject tasks): `IExcelTemplateWriter`, `CellWriteEntry` | `IExcelTemplateWriter.cs` |
| JSON editor file port: `IEditableTextFileStore` (+ `EditableTextFile`, `FileStamp`, …) | `IEditableTextFileStore.cs` |
| Validation output: `ValidationReport`, `ValidationFinding`, `ValidationCheck`, `FindingEvaluation`; checklist: `IFeedbackChecklistWriter`, `FeedbackChecklistRow`, `FeedbackChecklistWriterOptions`, `ChecklistColumn` | `Validation/*.cs` |
| CLQ/RLQ reporting: `HtmlDiffReportData`, `HtmlDiffQuestion`, `HtmlDiffChangedQuestion`, `HtmlDiffUnchangedQuestion`, `IHtmlReportWriter` | `Reporting/HtmlDiffReportData.cs`, `Reporting/IHtmlReportWriter.cs` |
| General Data reporting: `HtmlDiffGeneralDataReportData` + `HtmlDiffGeneralData*` members, `IHtmlGeneralDataDiffReportWriter` | `Reporting/HtmlDiffGeneralDataReportData.cs`, `Reporting/IHtmlGeneralDataDiffReportWriter.cs` |
| Cell-range reporting: `HtmlDiffCellRangeReportData`, `HtmlDiffCellRangeChangedCell`, `HtmlDiffCellRangeUnchangedCell`, `IHtmlCellRangeDiffReportWriter` | `Reporting/HtmlDiffCellRangeReportData.cs`, `Reporting/IHtmlCellRangeDiffReportWriter.cs` |

Non-obvious semantics live where they apply: workflow identity/group derivation under "Workflow
definition format" below; DV/CF capture, display and comparison (no muting — the old List-CF mute is
gone, despite stale `CfChanged` comments in `HtmlDiffReportData.cs`/`RiskLevelQuestionDiffResult.cs`) and sheet-order tabs in the diff skills.

### Per-sheet specifics

CLQ / RLQ / GD per-sheet diff specs and the cross-sheet diff conventions are
documented in skills, loaded on demand:
`.claude/skills/{clq-diff,rlq-diff,gd-diff,diff-task-conventions}/SKILL.md`.
A prompt may name a skill explicitly to force-load it.

### Task families

Diff tasks come in two families:
- **Special-purpose, per-sheet** (`ControlLevelQuestionDiff`, `RiskLevelQuestionDiff`,
  `GeneralDataDiff`): each has its own config record, parser, and engine because the sheet
  structure and the matching it requires demand it; settings load from external configuration
  file(s) named by node parameters. CLQ/RLQ share `HtmlQuestionDiffReportWriter`; GD has its own.
- **General-purpose, parameter-driven** (`CellRangeDiff`): compares two workbooks cell-by-cell
  at the same address over configured ranges — no matching, no sections — and is reusable across
  structurally simple sheets. It has **no config file**: all settings (files, sheets, A1 `ranges`,
  `compareScope`) are inline node parameters — see the `cell-range-diff` skill.

### Validation tasks

Questionnaire **validation** tasks check a current-year response against the empty auditor template
(within-year: structure, frozen values, frozen constraints, input validity) and the previous-year
response (cross-year: question identity), emitting a `ValidationReport` consumed by
`FeedbackChecklistAssembler`. They are documented in skills, loaded on demand:
`.claude/skills/{clq-validation,clq-validation-v02,rlq-validation,gd-validation,rle-validation}/SKILL.md`.

All validation stacks run on the version-neutral `ItrqTool.Tasks.QuestionnaireValidation` core: a per-version
record (`: IAlignmentIdentity`), a config, a `…Profile.Build` that composes declarative extension
primitives (CLQ also the 18-finding `ClqBaselineChecks` baseline, config `: IClqBaselineConfig`), and a
thin task that calls into `ValidationPipeline`, whose entry points nest from full-IO down to pre-aligned:
`Run` (read + parse + DV-patch ×3) → `RunFromParsed` (IO-free; findings only) → `RunFromParsedGated`
(`AlignmentEngine.Align`) → `RunFromAlignedGated` (catalogue/gate/baseline/extension chain). Single-row validators (e.g. CLQ) call `Run`; multi-row
validators that supply their own bespoke parser (RLQ-v01/v02) call `RunFromParsedGated` directly
(the identity-gate overload, `HaltOnMalformedKeys:true`) after their own read/parse/patch; GD and
RLE call `RunFromAlignedGated` directly, owning their alignment.
- **`clq-validation` (v01)** — `ClqV01Profile`; column map D/E/F/H/I/J/**M**/**N**, no K stability column.
- **`clq-validation-v02`** — `ClqV02Profile`; inserts answer-stability at **K** (provided-by → N, xref-id → O).
- **RLQ-v01/v02** (`RiskLevelQuestionValidation_v01` / `_v02`) — `RlqV01Profile` / `RlqV02Profile`; bespoke
  multi-row parser (`RlqV0xQuestionParser`, equal-XrefId grouping, merged once-per-question cells); task calls
  **`RunFromParsedGated`** (identity gate, `HaltOnMalformedKeys:true`). See the `rlq-validation` skill.
- **GD** (`GeneralDataValidation_v01`; `GeneralDataValidation_v02_prev_v01` = v02 current/template with a
  v01 previous lifted into v02 shape) — own parser, DV patcher and qid-join aligner, enters at
  **`RunFromAlignedGated`**; a pre-align section-header gate halts (task still succeeds). See `gd-validation`.
- **RLE** (`RiskLevelExposureValidation_v01`, sheet "IT Risk Level Assessment") — two-row domains (name in D,
  answers on the row below), own reader and by-name aligner, a domain-name gate halts. See `rle-validation`.

**Inject tasks** (previous-year response → current-year template; each version pair VCP-frozen):
`ControlLevelQuestionInject_v02_to_v01`, `RiskLevelQuestionInject_v01_to_v02`,
`RiskLevelQuestionInjectED_v01_to_v02`, `GeneralDataInject_v01_to_v02`, and the parameter-driven
`CellRangeInject`. See the `inject-tasks` skill.

### Worksheet-structure gate

Every questionnaire validation and inject task first proves each input worksheet IS the expected
version: `StructureGate.VerifyAll` → `IWorksheetStructureMediator` compares header cells against the
shipped `schemas/<q>-<vNN>.structure.json` (e.g. `rlq-ed-v01`); GD and RLE validation use the headers of their structure files (`configs/gd-vNN.json`, `configs/rle-v01.json`) instead. Outcomes stay distinct: **Match**; **Mismatch** → one Fatal
`structure.unexpected-worksheet-structure` finding per workbook (validation: prepended to the report,
task still succeeds; inject: emitted as Errors, task fails, nothing written); **AssetError** (schema
missing/unparseable/unsupported `schemaFormatVersion`) → `Succeeded:false`. A new shipped version
needs its own schema file. `CellRangeInject` and the diff tasks have no gate.

The cheap, supported change is **adding, removing, or altering a within-year input column** on the
core — see "Implementing an auditor-mandated column change" below. A change affecting **cross-year
identity or matching** (a new identity key, a different alignment basis) is out of the core's current
scope → duplicate-and-defer: stand up a new versioned stack rather than retrofitting the shared core.

---

## Workflow definition format (JSON)

Files live in `/workflows/*.json`. The loader reads all files in that directory at startup.

```json
{
  "hierarchicalPath": "ITRQ RefYear 2025:Stage 0",
  "name": "RLQ v02 Validation",
  "tasks": [
    { "id": "load-current", "type": "StaticFileSource", "inputs": {},
      "outputs": { "output": "current.xlsx" },
      "parameters": { "sourcePath": "trial-workbooks/rlq-v02/current.xlsx" } },
    { "id": "validate", "type": "RiskLevelQuestionValidation_v02",
      "inputs": { "currentResponse": "load-current.output", "…": "…" },
      "outputs": { "report": "rlq-v02-validation-report.json" },
      "parameters": { "configurationFullFilename": "configs/rlq-v02-validation-config.json" } }
  ]
}
```

`inputs`/`outputs` are required (may be `{}`); `parameters` is optional, string-valued, and
case-insensitively keyed. Output values are file names placed in the working directory. Relative
`configurationFullFilename`/config paths and `StaticFileSource.sourcePath` resolve against
`AppContext.BaseDirectory`; diff-task workbook paths are used verbatim.

**Input reference syntax:** `"taskId.outputKey"` — the loader splits on the first `.`.
A task with no inputs declares `"inputs": {}`.
Circular references and missing upstream keys are detected at load time (`WorkflowGraph` throws
`WorkflowDefinitionException`); `JsonWorkflowLoader` records the file as a `WorkflowLoadFailure`.

**Workflow identity (`hierarchicalPath` + `name`, both required):**
The legacy top-level `"id"` field is rejected with a rename message. `hierarchicalPath` may contain
`:` separators (e.g. `"ITRQ RefYear 2025:Stage 0"`); every path segment and the `name` must be a
filesystem-legal Windows folder name (no `<>:"/\|?*` or control chars, no trailing `.`/space, no
reserved device name). Identity = (`hierarchicalPath`, `name`): `IdentitySegments` = path segments +
`name`, `IdentityKey` joins them with `/`; a duplicate identity is a load failure, as is a resolved
working-directory path over 199 chars (259 minus a 60-char budget for output file names).

`JsonWorkflowLoader` derives `Group` from `hierarchicalPath` when the JSON `"group"` field is absent or `null`:
- path contains `:` → derived Group = **full path** (all segments form the group hierarchy).
  Example: path `"A:B"` → Group `"A:B"` → TreeView renders A → B → leaf.
- path has no `:` → derived Group = `null` (workflow appears under "Ungrouped").
- Explicit `"group"` field always wins; derivation is skipped.

**Leaf label:** `WorkflowListViewModel` uses `WorkflowDefinition.Name` as the TreeView leaf label,
falling back to `hierarchicalPath.Split(':').Last()` if `Name` is blank.

---

## Execution model — WorkflowSession

`WorkflowSession` lives in `ItrqTool.Application`. It manages all state for a single
workflow run. The user advances manually — there is no automatic execution loop.

```
WorkflowSessionStatus values:
  ReadyToRun      → a task is queued; the Run button is enabled
  Running         → current task is executing; the Run button is disabled
  AwaitingReview  → last task completed; user is reading results before advancing
  Completed       → all tasks finished successfully
  Failed          → a task returned Succeeded = false; no further advancement possible
```

**Execution sequence (per task):**
1. Resolve `InputPaths` from the completed tasks' recorded `OutputPaths`.
2. Resolve `OutputPaths` into the workflow's working directory (`<workflowDataRoot>/<IdentitySegments…>`).
3. Call `task.ExecuteAsync(context, ct)`.
4. If `result.Succeeded` is false → set status to `Failed`, stop.
5. Record the result. Advance `CurrentIndex`. Set status to `AwaitingReview` or `Completed`.

Each workflow has a dedicated, persistent working directory at
`<workflowDataRoot>/<path segment>/…/<name>` (one folder per `IdentitySegments` entry). `workflowDataRoot` comes from
appsettings.json `ItrqTool:WorkflowDataRoot` (env vars expanded; default `%USERPROFILE%\Documents\ItrqTool`).
`WorkflowSessionFactory.Create` computes the directory; `WorkflowSession`
exposes it via the `WorkingDirectory` property. The directory is
NOT created in the factory.

Files persist between tasks within a session. The first task execution of a fresh session wipes the
directory's contents first (stale files never bleed into a new run); later executions do NOT wipe. The
app never cleans working directories on close or startup — users collect deliverables when they choose.

If the wipe fails (e.g. a file locked by Excel), the session sets `Status = Failed` and returns one
`Error` message; the "first execution" flag flips only on a successful wipe, so the user can close
Excel and re-run.

---

## Task authoring checklist

Follow these steps exactly when adding a new task type.

**Step 1 — Create the class in `ItrqTool.Tasks`** (`Tasks/{TaskType}Task.cs`):

```csharp
public sealed class MyNewTask : IWorkflowTask
{
    // Domain interfaces (e.g. IExcelStructureReader), Tasks-internal services (e.g.
    // IWorksheetStructureMediator), ILogger<T>. Never ClosedXML/Infrastructure/Presentation types.
    public MyNewTask(/* see comment above */) { }

    public string TaskType => "MyNew";  // ← must match "type" field in JSON exactly

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();
        try
        {
            // ctx.InputPaths["key"] / ctx.OutputPaths["key"] / ctx.Parameters["key"]
            // ... business logic; a business-rule failure RETURNS Succeeded:false ...
            return new TaskResult(Succeeded: true, messages, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }   // always rethrow cancellation
        catch (Exception ex)
        {
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }
}
```

**Step 2 — Add the workflow JSON entry** in `/workflows/{workflow}.json`.
The `"type"` value must equal the `TaskType` property string. Also add the task's entry to the end-user
task library in `publish-assets/README.html` (`deployment` skill; `ReadmeTaskLibraryTests` enforces it).

**Step 3 — Write tests** in `ItrqTool.Tasks.Tests`.
At minimum: success path, failure path (bad input), cancellation respected.

**Step 4 — Verify architecture tests still pass:** `dotnet test tests/ItrqTool.Architecture.Tests`.

No manual DI registration is needed. Scrutor scans `ItrqTool.Tasks` on startup
and registers all `IWorkflowTask` implementations automatically.

---

## Excel reading

Tasks that process xlsx files inject **`IExcelStructureReader`** from `ItrqTool.Domain`
(implemented by `ClosedXmlExcelStructureReader`). Do NOT use `IExcelReader`: its
`ClosedXmlExcelReader` implementation is an unimplemented stub (every method throws).

- `ReadRows(file, sheet)` — every row with at least one non-blank cell, cells keyed by column letter.
- `ReadCells(file, sheet, a1Ranges)` — every address in the ranges, INCLUDING blank cells and cells
  that carry only DV/CF (the blank-safe read used for DV patching and header checks).
- `ResolveDefinedNameValues` / `GetWorksheetNames` — named-range List DV vocabulary; diagnostics.

Each `ExcelCellStructure` carries the cell text, the DV and CF rule fields, and `NativeValue` (the
locale-safe CLR value — a `double` for numbers — used for typed inject writes and numeric
comparisons; never re-stringify it into the text). Inject tasks write through
`IExcelTemplateWriter.Populate`, which preserves the template's effective cell formatting.
A missing sheet throws `ArgumentException` (the task converts it to `Succeeded:false`).

**Never reference ClosedXML in `ItrqTool.Tasks`.** This will be caught by the architecture tests.
See the diff skills for the DV/CF capture, display, and comparison rules.

---

## Presentation layer conventions

WPF on .NET 10 (`net10.0-windows`), MVVM via CommunityToolkit.Mvvm source generators
(`[ObservableProperty]`, `[RelayCommand]`). ViewModels in
`ItrqTool.Presentation/ViewModels/`, Views (XAML) in `ItrqTool.Presentation/Views/`.

UI-model surrogate records in `src/ItrqTool.Presentation/UIModels/` (authoritative for
signatures) keep Domain types off the bindable surface (non-negotiable rule 5):
`WorkflowListItem`, `WorkflowGroupItem`, `WorkflowLoadFailureItem`, `TaskRowItem` +
`TaskRowStatus`, `TaskParameterItem`, `LogEntry`. None may leak a Domain type onto a
bindable surface.

`AddItrqToolServices(this IServiceCollection, string workflowsDirectoryPath, string
workflowDataRoot)` in `ItrqTool.Presentation` is the **single source of truth for the
production object graph** — never duplicate registrations elsewhere. App.OnStartup and the
integration tests both call it.

The in-app JSON editor (workflow + config files; config files get a syntax check only) is
documented in the `json-editor` skill. The shell/navigation pattern, `WorkflowRunViewModel` and
`WorkflowListViewModel` behaviour are documented in the `presentation-conventions` skill — force-load it by name when working
on any view model, XAML view, UI-model record, or navigation.

---

## Logging

Microsoft.Extensions.Logging is the standard logging API throughout the app — every
layer logs through `ILogger<T>`. The composition root registers two providers:

- **UiLogSinkProvider** (`ItrqTool.Presentation.Logging`) — pushes events into an
  observable in-memory `UiLogSink` bound to the run-view log panel.
- **Serilog** (`Presentation`) — writes a rolling daily file under
  `%USERPROFILE%\Documents\ItrqTool\logs` by default; configurable via
  `ItrqTool:LogsDirectory` in appsettings.json. Used for crash/postmortem forensics.

Both providers receive every log event MEL dispatches. Minimum level: Information.
Debug and Trace events are suppressed.

The UI sink is cleared on every `WorkflowRunViewModel.InitializeFor`, so each
workflow run starts with a fresh in-app log. The file log is NOT cleared — it
accumulates over the day and rolls at midnight; 14 days of files are retained.

File output template:
```
{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}
```

Tasks SHOULD inject `ILogger<TTask>` and use it for diagnostic progress messages
(Information for normal steps, Warning for recoverable issues, Error for failures).
`TaskResult.Messages` SHOULD be reserved for curated outcome summaries shown in the
result panel after the task completes — typically 1–3 messages.

---

## Testing requirements

### Architecture tests (`ItrqTool.Architecture.Tests`)
Must cover all five dependency rules listed in the Non-negotiable rules section.
Use `NetArchTest.Rules` with `FluentAssertions`.

### Domain tests (`ItrqTool.Domain.Tests`)
- `WorkflowGraph`: topological sort correctness, cycle detection (must throw), 
  missing input reference detection (must throw), single-node graph, 
  disconnected multi-root graph.
- `ExcelCellValue.As<T>()`: type resolution for all supported CLR types.

### Application tests (`ItrqTool.Application.Tests`)
- `WorkflowSession`: all status transitions, input path resolution from upstream outputs,
  output path placement in working directory, hard stop on `Succeeded = false`,
  cancellation propagation, `Completed` state after last task succeeds,
  wipe-on-first-execution (pre-populated stale files deleted before first task's output written).

### Infrastructure tests (`ItrqTool.Infrastructure.Tests`)
- `JsonWorkflowLoader`: empty dir, empty/valid task lists, malformed JSON, missing required field,
  cycle, missing reference, identity/segment/path-length rejections, mixed valid+invalid files,
  non-JSON ignored, missing directory (throws `DirectoryNotFoundException`).

### Task tests (`ItrqTool.Tasks.Tests`)
Each task implementation must have:
- A success path test with a representative input file (use temp files).
- A failure path test (malformed input, missing expected column, etc.).
- A cancellation test verifying `OperationCanceledException` propagates.

Per-sheet diff-task test specifics are documented in the relevant sheet skill
(`.claude/skills/{clq-diff,rlq-diff,gd-diff}/`).

**Current test counts (baseline — the always-on verification anchor):**
Architecture 14, Domain 13, Application 57, Tasks 1653, Infrastructure 178, Integration 315
— **2230 total**.

### Integration tests (`ItrqTool.Integration.Tests`)
The workflow-level tests build the real object graph via `CompositionRoot.AddItrqToolServices`.
- Smoke: a temp workflow runs to `Completed`; every declared output exists, every result `Succeeded`.
- DI smoke: every Scrutor-discovered `IWorkflowTask` resolves via `ITaskRegistry.FindTask`.
- Second session: a fresh session for the same workflow wipes a planted stale file on its first task.
- Per-stack trials (`ClqV01/`, `RlqV02/`, `RlqEDInject/`, …): exact-set perturbation + end-to-end runs
  of the committed trial workflows (see the stack's skill).

---

## DI registration (composition root in `ItrqTool.Presentation`)

`App.OnStartup` configures `Log.Logger` (Serilog) BEFORE calling
`services.AddItrqToolServices(workflowsDirectoryPath, workflowDataRoot)`. The source,
`src/ItrqTool.Presentation/CompositionRoot.cs`, is authoritative; in summary it registers:

logging (Serilog + `UiLogSinkProvider`); every Domain Excel/report/checklist writer interface and
`IWorkflowLoader` as singletons; the worksheet-structure gate (`IWorksheetStructureMediator`, schemas
base dir = `AppContext.BaseDirectory`); every `IWorkflowTask` via a Scrutor scan (transient — no
manual registration); `ITaskRegistry`, `WorkflowSessionFactory`, and the view models + `MainWindow`
as singletons.

`IWorkflowTaskMarker` (`ItrqTool.Tasks`, no members) is only Scrutor's assembly anchor.

---

## Adding new capabilities — checklists

### Adding a new task type
Follow the "Task authoring checklist" above. Single-class tasks live in `ItrqTool.Tasks/Tasks/`;
a task with its own config/parser/mapper lives in its family folder (e.g. `RiskLevelQuestionInjectED/`).

### Adding a new workflow
1. Create `{name}.json` in `/workflows/`.
2. All referenced `"type"` values must match existing task `TaskType` strings.
3. Verify the JSON loads without error by running the application.
4. No code changes required.

### Adding a new infrastructure capability (e.g. CSV reading)
1. Define the interface in `ItrqTool.Domain`.
2. Implement it in `ItrqTool.Infrastructure` using whatever NuGet package is appropriate.
   Add the package only to `ItrqTool.Infrastructure`.
3. Register the implementation in the composition root.
4. Update this file: add the package to the technology stack table, document the interface.

### Changing a domain type signature
1. Update the source in `src/ItrqTool.Domain/` (authoritative for signatures).
2. Update the relevant call sites.
3. Architecture tests and unit tests will identify all call sites that need updating.

### Implementing an auditor-mandated column change

> **Read under "Version contract permanence" (VCP):** this procedure stands up the change on a NEW or
> under-development version's stack — it never mutates a *shipped* version's contract. When the auditor
> changes a shipped version's structure, that is a new version (vN → vN+1), and the steps below apply to
> that new version's config / record / profile, not to a frozen shipped one.

When the auditor adds, removes, or moves a **within-year input column** in a questionnaire template,
for a validator built on the core (`clq-validation-v02`, RLQ-v01/v02, and later), **on a new or under-development
version stack** (never a shipped version in place):
1. Update the config JSON (column letters) and the config record plus its `Validate()` rules.
2. If the column carries its own data, add a field to the per-version question record and read it in
   the profile's `RecordFactory`; declare a DV-role for it when it has data-validation.
3. Express the check through the profile's **extension primitives** (`RequiredInputCell` /
   `FrozenConstraintCell`) — do not hand-write a bespoke check when a primitive fits.
4. Update the production-config asset test (column letters, section-parse count) and add a
   perturbation test that proves the new findings as an exact set.
5. Update the `clq-validation-v02` skill; bump the test baseline only if the count changed.

This is the supported, cheap path. A change that touches **cross-year identity or matching** is out
of scope — duplicate-and-defer to a new versioned stack (see "Validation tasks"). Full step-by-step
with the worked v02 "add column K" example: the `auditor-change-runbook` skill. Human developers doing
the change by hand (real file paths, before/after snippets, build/test/land steps) should use the guide
at `docs/guides/auditor-mandated-changes.md`.

---

## Deployment

Publishing & runtime paths: see `.claude/skills/deployment/SKILL.md`.

---

## Maintaining this file

This codebase uses Claude Code's layered documentation model:

- **CLAUDE.md = always-on governance.** Loaded every session. Holds: the hard
  constraints, architecture overview, conventions, build/test commands, and the
  test-count baseline. The "why" and "where," not the "what."
- **Skills (`.claude/skills/<name>/SKILL.md`) = on-demand task knowledge.** Only a
  skill's `name` + `description` are loaded at startup; the body loads when Claude
  judges the task relevant, or when a prompt names the skill explicitly to
  force-load it. Sheet-specific specs and infrequent task guides (publishing) live
  here. Current skills: `diff-task-conventions`, `clq-diff`, `rlq-diff`, `gd-diff`,
  `cell-range-diff`, `clq-validation`, `clq-validation-v02`, `rlq-validation`, `gd-validation`,
  `rle-validation`, `inject-tasks`, `auditor-change-runbook`, `presentation-conventions`, `json-editor`,
  `deployment`.

**Hard constraints never move to a skill.** Every non-negotiable rule, the
conservative-input posture, and the detect-everything principle stay in CLAUDE.md
verbatim. A skill that failed to trigger would leave a load-bearing constraint out
of context — so they must always be in the always-on file.

Update `CLAUDE.md` whenever:
- A new domain type is introduced or an existing one changes signature (update the
  inline core-contract block or the source-pointer index; full signatures live in
  the source).
- A documented domain type, UI-model type, view model, or file is **removed or renamed**
  (update the pointer or delete the reference — never leave a dangling name; this is the
  gap that produced the phantom result-panel VMs).
- A new NuGet package is added to any project.
- A new project is added to the solution.
- A new convention is established (e.g. a new naming rule, a new file location).
- A rule is intentionally relaxed or tightened.

Update the relevant **skill** when sheet-specific or task-specific reference
changes (a config format, a parser detail, a report shape, publish flags). Add a
new skill when a new sheet or lifecycle step arrives; keep its `description`
concrete and keyword-rich so it triggers reliably.

Keep this file **under 40,000 characters** (the always-on limit): move reference detail to a
skill rather than growing it. `.claude/settings.local.json` (per-machine Claude Code permission
state) is deliberately untracked; audit it on the developer's machine.

### Report & diagnostics paths (nested repo)
The git root is the OUTER dir; the project is the INNER `<root>/ItrqTool` (holds the slnx, src/, tests/,
configs/, workflows/, .claude/). Anchor every write pwd-independently: `PROJ="$(git rev-parse --show-toplevel)/ItrqTool"`,
then write reports to `"$PROJ/reports/…"` and diagnostics to `"$PROJ/diagnostics/…"`. After writing, run
`git status` and confirm the file shows under inner `ItrqTool/reports|diagnostics/…` (never a bare
`reports|diagnostics/…` in the outer root). Both folders are gitignored — never commit their contents.
