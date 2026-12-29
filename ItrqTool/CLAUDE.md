# CLAUDE.md — Architectural governance

Read this file fully before writing any code, creating any file, or adding any NuGet package.
This document, together with the rule files it indexes ("Where the rest lives"), is the authoritative
source of truth for every structural and convention decision in this codebase. When in doubt, follow what is written here rather than general .NET conventions.

This file holds always-on governance: hard constraints, architecture overview, build/test commands, and
the test-count baseline. Area conventions live in path-scoped rule files under `.claude/rules/`, and
task-specific reference (per-sheet specs, publishing) in on-demand **skills** under
`.claude/skills/<name>/SKILL.md` — see "Where the rest lives" and "Maintaining this file".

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
   Run `dotnet test tests/ItrqTool.Architecture.Tests` before considering any task complete.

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
question text (exact, only the line-break style is ignored), number, section and chapter; and for every cell the
layout file names its text, the full data-validation rule (type, operator, both values, the items behind a dropdown
reference) and all its conditional formats. Blanket CF additions, wholesale renumbering, operator-only changes,
case or spacing changes — all are reported. Muting "presentational noise" is explicitly **not** a goal. When a
delta is ambiguous, surface it. The configured sections are the boundaries: what lies outside, and columns the
layout file does not name, is not compared but named in one notice.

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

"Frozen" elsewhere in this document, the rule files and the skills therefore means *stable — do not migrate or churn gratuitously*,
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

## Where the rest lives

`CLAUDE.md` holds only what must always be in context. Area conventions live in **path-scoped rule files**
(`.claude/rules/*.md`), which load when Claude reads or edits a matching file; per-sheet and per-task specs live
in **skills** (`.claude/skills/<name>/SKILL.md`), which load by topic. **Before planning work in an area, read its
rule file** — it may not have loaded yet if no matching file was opened.

| Rule file | Covers | Loads for |
|---|---|---|
| `.claude/rules/tasks.md` | core task contract (`IWorkflowTask`, `TaskExecutionContext`, `TaskResult`), task families, identity checks, inject tasks, worksheet-structure gate, task authoring checklist, parameter paths, logging in tasks, Excel reading | `src/ItrqTool.Tasks/**`, task and integration tests, the contract's Domain files, `schemas/**`, `configs/**` |
| `.claude/rules/validation.md` | validation tasks and the standard rules for all validators, auditor-mandated column changes | validation code and tests, structure-file loaders, the feedback checklist, `src/ItrqTool.Domain/Validation/**`, `configs/**` |
| `.claude/rules/workflows.md` | workflow JSON format, output-name placeholders, execution model (`WorkflowSession`), adding a workflow | `workflows/**`, `src/ItrqTool.Application/**`, the workflow loader, the workflow Domain types, file tasks, and their tests |
| `.claude/rules/domain.md` | Domain type index, changing a domain type signature | `src/ItrqTool.Domain/**`, Domain tests |
| `.claude/rules/presentation.md` | WPF/MVVM conventions, logging providers, DI registration | `src/ItrqTool.Presentation/**`, view-model and editor integration tests |
| `.claude/rules/testing.md` | test requirements per test project | `tests/**` |
| `.claude/rules/packages.md` | technology stack (exact packages), adding an infrastructure capability | `*.csproj`, `Directory.Build.props`, `ItrqTool.slnx`, `src/ItrqTool.Infrastructure/**` and its tests |

Always-on rules from those areas:
- The `TaskType` string of a task class must exactly match the workflow JSON `"type"` (non-negotiable rule 4).
- Use only the NuGet packages listed in `.claude/rules/packages.md`; a new package is added there with its reason.
- `AddItrqToolServices` (`src/ItrqTool.Presentation/CompositionRoot.cs`) is the single source of truth for the
  production object graph — never duplicate registrations elsewhere.
- An auditor template change: decide the scope gate first — within-year input column (cheap path on the core)
  or cross-year identity/matching (new versioned stack). See "Implementing an auditor-mandated column change"
  in `.claude/rules/validation.md`.

---

## Build and test

```
dotnet build ItrqTool.slnx
dotnet test tests/ItrqTool.Architecture.Tests   # must stay green (non-negotiable rule 6)
dotnet test ItrqTool.slnx                        # full suite, about 7 minutes: run once before landing
```

**Current test counts (baseline — the always-on verification anchor):**
Architecture 14, Domain 38, Application 67, Tasks 2780, Infrastructure 204, Integration 686
— **3789 total**.

---

## Deployment

Publishing & runtime paths: see `.claude/skills/deployment/SKILL.md`.

---

## Maintaining this file

This codebase uses Claude Code's layered documentation model:

- **CLAUDE.md = always-on governance.** Loaded every session. Holds: the hard constraints, the architecture
  overview, the index of rule files, build/test commands, and the test-count baseline. The "why" and
  "where," not the "what."
- **Rule files (`.claude/rules/*.md`) = area conventions, loaded by path.** Each has a `paths:` frontmatter (a
  YAML list of globs relative to this folder) and loads when Claude reads or edits a matching file. A rule file
  without `paths` loads at startup like CLAUDE.md, and an unparsable `paths` loads unconditionally — keep the
  frontmatter valid. A new rule file needs a row in "Where the rest lives".
- **Skills (`.claude/skills/<name>/SKILL.md`) = on-demand task knowledge.** Only a skill's `name` +
  `description` are loaded at startup; the body loads when Claude judges the task relevant, or when a prompt
  names the skill explicitly to force-load it. Sheet-specific specs and infrequent task guides (publishing) live
  here. Current skills: `diff-task-conventions`, `clq-diff`, `rlq-diff`, `gd-diff`,
  `cell-range-diff`, `clq-validation`, `clq-validation-v02`, `rlq-validation`, `gd-validation`,
  `rle-validation`, `gcl-validation`, `isa-validation`, `inject-tasks`, `identity-check`, `auditor-change-runbook`, `presentation-conventions`, `json-editor`,
  `deployment`, `file-tasks`.

**Hard constraints never move out of CLAUDE.md.** Every non-negotiable rule, the conservative-input posture,
the detect-everything principle and VCP stay here verbatim. A rule file that did not load, or a skill that
failed to trigger, would leave a load-bearing constraint out of context.

Update the matching layer whenever:
- A new domain type is introduced or an existing one changes signature → `.claude/rules/domain.md` (or the core
  task contract in `.claude/rules/tasks.md`); full signatures live in the source.
- A documented domain type, UI-model type, view model, or file is **removed or renamed** → update the pointer
  wherever it is named (never leave a dangling name; this is the gap that produced the phantom result-panel VMs).
- A new NuGet package is added to any project → `.claude/rules/packages.md`.
- A new project is added to the solution → "Solution structure" here, and the rule files' `paths`.
- A new convention is established (e.g. a new naming rule, a new file location) → the area's rule file; here
  only if it must always be in context.
- A rule is intentionally relaxed or tightened → wherever it lives.

Update the relevant **skill** when sheet-specific or task-specific reference changes (a config format, a parser
detail, a report shape, publish flags). Add a new skill when a new sheet or lifecycle step arrives; keep its
`description` concrete and keyword-rich so it triggers reliably.

There is no size budget. After a change, check the size of the files you touched: Claude Code warns from 40,000
characters per file, and only CLAUDE.md costs context in every session — new detail belongs in a rule file or a
skill. `.claude/settings.local.json` (per-machine Claude Code permission state) is deliberately untracked; audit
it on the developer's machine.

### Report & diagnostics paths (nested repo)
The git root is the OUTER dir; the project is the INNER `<root>/ItrqTool` (holds the slnx, src/, tests/,
configs/, workflows/, .claude/). Anchor every write pwd-independently: `PROJ="$(git rev-parse --show-toplevel)/ItrqTool"`,
then write reports to `"$PROJ/reports/…"` and diagnostics to `"$PROJ/diagnostics/…"`. After writing, run
`git status` and confirm the file shows under inner `ItrqTool/reports|diagnostics/…` (never a bare
`reports|diagnostics/…` in the outer root). Both folders are gitignored — never commit their contents.
