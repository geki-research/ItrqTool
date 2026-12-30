---
paths:
  - "src/ItrqTool.Tasks/*Validation*/**"
  - "src/ItrqTool.Tasks/Tasks/*Validation*.cs"
  - "src/ItrqTool.Tasks/QuestionnaireStructure/**"
  - "src/ItrqTool.Tasks/GeneralData/**"
  - "src/ItrqTool.Tasks/FeedbackChecklist/**"
  - "src/ItrqTool.Tasks/Tasks/FeedbackChecklistAssemblerTask.cs"
  - "src/ItrqTool.Domain/Validation/**"
  - "src/ItrqTool.Infrastructure/Excel/ClosedXmlFeedbackChecklistWriter.cs"
  - "tests/**/*Validation*/**"
  - "tests/**/*FeedbackChecklist*"
  - "tests/ItrqTool.Integration.Tests/ClqV0*/**"
  - "tests/ItrqTool.Integration.Tests/RlqV0*/**"
  - "tests/ItrqTool.Integration.Tests/GdV0*/**"
  - "tests/ItrqTool.Integration.Tests/RleV0*/**"
  - "tests/ItrqTool.Integration.Tests/GclV0*/**"
  - "tests/ItrqTool.Integration.Tests/IsaV0*/**"
  - "configs/**"
---

# Validation tasks: the stacks on the QuestionnaireValidation core, the standard rules for all validators, and auditor-mandated column changes.

Moved from CLAUDE.md; loads when Claude reads or edits a matching file. The hard constraints in CLAUDE.md (non-negotiable rules, input posture, VCP) apply here too.

### Validation tasks

Questionnaire **validation** tasks check a current-year response against the empty auditor template
(within-year: structure, frozen values, frozen constraints, input validity) and the previous-year
response (cross-year: question identity), emitting a `ValidationReport` consumed by
`FeedbackChecklistAssembler`. They are documented in skills, loaded on demand:
`.claude/skills/{clq-validation,clq-validation-v02,rlq-validation,gd-validation,rle-validation,gcl-validation,isa-validation}/SKILL.md`.

**Standard rule — auditor rewording** (PO decision 2026-12-14, all response validators, shipped versions included):
when the response's question text is identical to the empty template's, a wording change since last year is the
auditor's; the identity key carries the identity, so there is no diverged-text finding and the cross-year checks run.
Whether a template key still means the same question as last year is for separate template tasks, not validation.

**Standard rule — cross-year matching by XrefId only** (PO decisions 2026-12-21, shipped versions included): every CLQ, RLQ
and GD validation task compares a question with last year's question of the same XrefId whatever the wording; CLQ's conflict
and lookalike and CLQ's and GD v01's text-diverged findings no longer occur (their ids stay valid in `severityOverrides`).
Question text is never used to match years. Details: `clq-validation`, `rlq-validation`, `gd-validation`.

**Standard rule — changed question text** (user decision 2026-12-21, shipped versions included): every CLQ, RLQ and GD
validation task reports a question text that differs from the empty template's as `static-cell.reference-text-altered`
(Warning; exact comparison). RLQ and GD (`QuestionTextAlteredCell`) quote both texts, GD once per text cell; CLQ keeps its
message, which also covers guidance, chapter and section. Details: `rlq-validation`, `gd-validation`, `clq-validation`.

**Standard rule — configured sections are the boundaries** (user decision 2026-12-28, shipped versions included): a chapter
or section header row (CLQ, RLQ, GD) that doesn't hold the structure file's `expectedName` in ANY of the three workbooks,
an empty one included, stops the run: Fatal `structure.section-header-mismatch` per header, report `Halted=true`, nothing
else is checked (`QuestionnaireStructure/SectionHeaderGate`; Ordinal, CLQ and RLQ with spaces collapsed, GD exact). Content outside the configured
sections is never read or reported.

**Standard rule — auditor texts** (user decision 2026-12-28, RLQ and GD, shipped versions included): question number,
guidance, requested format and requested explanation are compared with the empty template like the question text, one
finding per changed cell. The template also decides whether an explanation is requested. Details: `rlq-validation`.

**Standard rule — unknown parameters** (user decision 2026-12-28, validation and identity tasks): a parameter the task
doesn't know (letter case ignored, as in the workflow loader) stops it, naming the parameter and the known ones (`QuestionnaireValidation/Config/KnownParameters`). A new
parameter must be added to that list.

**Standard rule — unreadable dropdown lists** (user decision 2026-12-28, all validators): a List source that can't be read
(missing sheet, `#REF!`, a formula such as `OFFSET` or `INDIRECT`, broken name) leaves the list unresolved, so the check that needs it gives its
`…dv-vocabulary-unresolvable` finding; the task doesn't fail (a locked or missing workbook still fails it). `DvRangeRefResolver` reads each distinct source once per
workbook, and only for cells with a conformance check. The previous response's lists are not resolved.

**Standard rule — two rules on one cell** (user decisions 2026-12-28 and 2026-12-29, all validators): a cell inside the
sections with two different data-validation rules gives a Warning in the task's messages, never a finding; the checks use
the rule Excel enforces. Construct the reader field as `OverlappingRuleCollector` and read the rows with its `ReadRows`
overload for a layout, or call its `Note` where a sheet reader reads the cells it evaluates. Details: "Two data-validation rules on one cell" in `.claude/rules/tasks.md`.

**Consistency rules** (PO decisions 2026-12-21; GD and RLQ validation): semantic checks between numeric answers of the
current response come from an optional rule file (`consistencyRulesFullFilename`), never from code, so a shipped version's
findings do not change without it. A finding about several answers lists cells, question numbers and providers with `; `
and has a generic question text. Details: `gd-validation`.

**Standard rule — `RequestedData`** (PO decision 2026-12-17, all validation tasks, shipped versions included): GD/RLQ question and answer findings carry the sheet's
requested-type cell (F) as-is; findings about the requested explanations carry F plus the requested explanation (I)
on a second line; everything else (CLQ, RLE, findings not about one question) carries the optional node parameter
`requestedDataNotApplicable` (default `N/A`). Details: `clq-validation-v02`.

**Standard rule — answer deviation** (PO decision 2026-12-17, all validators, shipped versions included):
`cross-year.answer-deviation` is Information by default. GD/RLQ (relative) quote both values plus the material-change
answer (L) (`DeviationMessages`) and share their arithmetic (`AnswerDeviation`); CLQ (absolute) keeps its message. Details: `rlq-validation`, `gd-validation`, `clq-validation`.

**Standard rule — changed DV rule** (2026-12-17, all validators, shipped versions included): `…validation-rule-changed`
names both rules (`DvRuleMessages.RuleChanged`).

All validation stacks run on the version-neutral `ItrqTool.Tasks.QuestionnaireValidation` core: a per-version
record, a config, a `…Profile.Build` that composes declarative extension primitives, and a thin task that
calls into `ValidationPipeline`. The core and its entry points (`Run`, `RunFromParsed`, `RunFromParsedGated`,
`RunFromAlignedGated`) are documented in `clq-validation-v02`; column maps, parsers, gates and findings in each
version's skill:

| TaskType | Skill |
|---|---|
| `ControlLevelQuestionValidation_v01` / `_v02` | `clq-validation` / `clq-validation-v02` |
| `ControlLevelQuestionValidation_v02_prev_v01` (v02 current/template, v01 previous); `ControlLevelQuestionValidation_v01_prev_v02` (v01 current/template, v02 previous) | `clq-validation` |
| `RiskLevelQuestionValidation_v01` / `_v02`; `RiskLevelQuestionValidation_v02_prev_v01` (v02 current/template, v01 previous) | `rlq-validation` |
| `GeneralDataValidation_v01`; `GeneralDataValidation_v02_prev_v01` (v02 current/template, v01 previous) | `gd-validation` |
| `RiskLevelExposureValidation_v01` (sheet "IT Risk Level Assessment") | `rle-validation` |
| `GrossCostsLossesValidation_v01` / `_v02` (sheet "Gross costs and losses"; template only, no previous response) | `gcl-validation` |
| `InformationSharingAgreementsValidation_v01` (sheet "Information sharing agreements") | `isa-validation` |

### Implementing an auditor-mandated column change

> **Read under "Version contract permanence" (VCP):** this applies to a NEW or under-development version's
> stack, never to a *shipped* version in place. When the auditor changes a shipped version's structure, that is
> a new version (vN → vN+1).

**Scope gate — decide this first:**
- **Within-year input column** added, removed, moved or altered: the cheap, supported path on the core. Follow
  the `auditor-change-runbook` skill (worked v02 "add column K" example). Express checks through the profile's
  extension primitives, not bespoke checks, and prove the new findings as an exact set.
- **Cross-year identity or matching** affected (a new identity key, a different alignment basis): out of the
  core's scope → duplicate-and-defer to a new versioned stack; never retrofit the shared core.

Human developers doing the change by hand use `docs/guides/auditor-mandated-changes.md`.
