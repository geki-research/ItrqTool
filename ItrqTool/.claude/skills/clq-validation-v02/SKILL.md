---
name: clq-validation-v02
description: CLQ_v02 validation task (ControlLevelQuestionValidationV02Task, TaskType "ControlLevelQuestionValidation_v02"), the first production consumer of the version-neutral QuestionnaireValidation core. Within-year checks (structure, frozen values/constraints, input validity) plus cross-year identity against the previous-year response, reproducing v01's 18-finding CLQ baseline catalogue PLUS three new answer-stability findings on the inserted column K. Configured like GD/RLQ: structure files configs/clq-v02.json (ClqStructure; currentStructureFullFilename + previousStructureFullFilename, previous read with its own geometry, in-memory structure gate) plus node parameters allowedAnswers, allowedStabilityAnswers, deviationThreshold (absolute whole number), severityOverrides (ClqValidationTaskSettings); runtime config shape (columns D/E/F/G/H/I/J/K/N/O — K inserted, provided-by shifted to N, xref-id to O vs v01's M/N; the legacy clq-v02-validation-config.json is read by CLQ inject only), the generic core surfaces it composes (ValidationPipeline and its nested entry points Run (incl. the previousProfile overload) / RunFromParsed / RunFromParsedGated / RunFromAlignedGated and which validator enters where, ClqV02Profile, DvPatcher, AlignmentEngine<T>, ClqBaselineChecks, RequiredInputCell/FrozenConstraintCell extension primitives, the FindingCatalogue, LayoutParser), the five-node trial workflow, and the synthetic trial (193-question corpus, baseline-zero + 3-finding stability exact-set + end-to-end). Load when working on the CLQ_v02 validation task, the generic questionnaire-validation core, or extending a validator with a new within-year input column.
---

# CLQ_v02 — Control-Level-Question validation (first citizen of the generic core)

`ControlLevelQuestionValidationV02Task` (TaskType `"ControlLevelQuestionValidation_v02"`, namespace
`ItrqTool.Tasks`) validates a current-year Control-Level-Question response against the empty auditor
template (within-year) and the previous-year response (cross-year), emitting a `ValidationReport` JSON
consumed by the downstream `FeedbackChecklistAssembler`. It is the **first production consumer of the
version-neutral validation core** (`ItrqTool.Tasks.QuestionnaireValidation`). v01 (the `clq-validation`
skill) also runs on the core; it differs in column map only (M/N instead of K/N/O, no K stability column).

## The generic core (`ItrqTool.Tasks.QuestionnaireValidation`)

`ValidationPipeline.Run<T>` wires: read (`IExcelStructureReader`) → parse (`QuestionParser` via the
profile's `RecordFactory`; `QuestionNumberParser` for prefix extract/strip) → DV-patch (`DvPatcher`,
one pass per DV-role) → align (CLQ: `XrefIdOnlyAligner`, cross-year by XrefId only, see `clq-validation`; otherwise `AlignmentEngine.Align<T>` where `T : IAlignmentIdentity`; copied-verbatim
`TextSimilarity` + `HungarianAlgorithm`, SectionBonus/NumberBonus 0.10, MatchThreshold 0.50) → baseline
checks (`ClqBaselineChecks.Run` — the 18 CLQ findings) + the profile's extension primitives →
`IReadOnlyList<ValidationFinding>`, wrapped in a `ValidationReport`. Sub-namespaces: `…/Alignment`,
`…/Checks`, `…/Parsing`, `…/Config`, `…/Findings`.

**Entry points and who uses them.** Every validation stack is a per-version record (`: IAlignmentIdentity`), a
config, a `…Profile.Build` that composes declarative extension primitives (CLQ also the 18-finding
`ClqBaselineChecks` baseline, config `: IClqBaselineConfig`), and a thin task that calls into
`ValidationPipeline`. Its entry points nest from full-IO down to pre-aligned:

| Entry point | Covers | Called by |
|---|---|---|
| `Run` | read + parse + DV-patch ×3, then `RunFromParsed`; an overload takes a `previousProfile` that reads the previous response in its own geometry (sheet, layout, record factory, same-index DV-role columns; same DV-role count required) — the single-profile form passes the profile twice; another overload takes the rows already read | single-row validators (CLQ v01/v02, with the overload) |
| `RunFromParsed` | IO-free; returns the findings only (a wrapper over `RunFromParsedGated`) | `Run`; the cross-version CLQ tasks |
| `RunFromParsedGated` | `AlignmentEngine.Align` (or `XrefIdOnlyAligner.Align` when the profile sets `CrossYearByXrefIdOnly`, as CLQ and RLQ do), then `RunFromAlignedGated`; returns findings + `Halted` | multi-row validators with their own parser (RLQ v01/v02), after their own read/parse/patch; they opt into the identity gate with `HaltOnMalformedKeys:true` |
| `RunFromAlignedGated` | catalogue → identity gate → baseline → extensions | validators that own their alignment (GD, RLE; the cross-version RLQ task via `XrefIdOnlyAligner`) |

Layout is parsed by `LayoutParser.Parse(chapterRows, sectionRows, chapterNameColumn, sectionNameColumn,
questionTextColumn)` (ns `…QuestionnaireValidation.Config`) → `QuestionnaireLayout(QuestionTextColumn,
Chapters, Sections)` (ns `…Parsing`) with `LayoutSection(SectionRow, FirstQuestionRow, LastQuestionRow,
NameColumn)`. **Two-phase validation:** structural errors when the structure file loads (`…StructureLoader`) or the
node settings parse (`ValidationTaskSettings` / `ClqValidationTaskSettings`); severity-override-key errors later inside
`ValidationPipeline.Run` (validated against the assembled `FindingCatalogue`).

`ValidationReport` / `ValidationReportSerializer` live in `ItrqTool.Tasks.Validation`. `ValidationFinding`
(ns `ItrqTool.Domain.Validation`) has 8 fields: `Check` (`ValidationCheck`), `Evaluation`
(`FindingEvaluation`), `CellAddresses`, `QuestionNumber`, `QuestionText`, `RequestedData`, `ProvidedBy`,
`CheckResult`.

**`RequestedData` convention (all validation tasks).** It is the checklist's "Requested data" column, there
to help the reader understand a finding:
- GD and RLQ findings about a question or answer carry the source sheet's requested-type cell (F) as-is;
  a blank F stays blank. GD reads F per answer at its anchor row (`GdAnswer.RequestedType`), RLQ per
  question (`RlqV0xQuestion.RequestedType`).
- Findings about the requested explanations (`ExplanationCompletenessCell`) carry F plus the row's
  requested-explanation cell (I), joined by a line break (`RequestedDataText.Combine`; a blank F gives I alone).
- Everything else carries the emitter's not-applicable text: every CLQ and RLE finding (no requested-type
  column), and findings not about one question (malformed key, worksheet structure, section-header gate,
  `ConfiguredTriggerInDvList`). The text is the optional node parameter `requestedDataNotApplicable`
  (default `N/A`, `QuestionnaireValidation/Config/RequestedDataParameter`), read by every validation task and
  carried by `ValidationPipelineProfile.RequestedDataNotApplicable` → `FindingEmitter.RequestedDataNotApplicable`;
  `StructureGate.VerifyAll` and the GD/RLE header gates take it as an argument.
- Mechanism: the generic checks take an optional `requestedDataSelector` (like `providedBySelector`); without
  one they emit the not-applicable text (`RequestedDataText.Resolve`). The GD per-answer checks read
  `answer.RequestedType` directly.

## Task contract

| | |
|---|---|
| **TaskType** | `ControlLevelQuestionValidation_v02` |
| **Parameters** | `currentStructureFullFilename` (current response + template) and `previousStructureFullFilename` (previous response): CLQ v02 structure files (absolute, or relative to `AppContext.BaseDirectory` via `ConfigPathResolver`); task settings `allowedAnswers`, `allowedStabilityAnswers`, `deviationThreshold` and `checkLastYearsAnswerColumn` (required), `severityOverrides` (optional); optional `requestedDataNotApplicable`, `allowedEmptyAnswersFullFilename` (see `clq-validation`, "Allowed-empty answers"). Same model and rules as v01 — see `clq-validation` "Structure files and task settings" (`ClqValidationTaskSettings.TryParse(parameters, withStability: true)`) |
| **Input** `currentResponse` | Current-year response workbook |
| **Input** `emptyTemplate` | Empty auditor template workbook |
| **Input** `previousResponse` | Previous-year response workbook |
| **Output** `report` | `ValidationReport` JSON (via `ValidationReportSerializer`) |

`Succeeded:false` ONLY for missing/invalid parameters, missing inputs/files, an invalid structure file
(`Structure file error (<path>): …`), a schema asset error or an unexpected exception. A `Fatal` finding is data in
the report — it does NOT fail the task. Ctor injects `IExcelStructureReader` + `IEnumerable<ISchemaVerificationStrategy>`
+ `ILogger<…>`. Flow: parameters → settings → files exist → `ClqStructureLoader.Load(json, "v02")` ×2 →
`structure.ToV02Config(settings)` (and the previous file's, geometry only) → `ClqV02Profile.Build(config,
previousConfig.XrefIdColumn)` + `ClqV02Profile.Build(previousConfig)` → structure gate (two in-memory mediators:
current + template, then previous) → read the rows once → chapter/section header stop (`SectionHeaderGate`, see
`clq-validation`) → `ValidationPipeline.Run(…, profile, previousProfile, …)` with the rows read → serialize.
`allowedStabilityAnswers` is a node parameter like `allowedAnswers` (user decision 2026-12-17).

For a **v01** previous year use `ControlLevelQuestionValidation_v02_prev_v01` — see `clq-validation`, "Previous year of the
other version" (also the reverse, `_v01_prev_v02`).

## Runtime config (`ControlLevelQuestionValidationV02Config : IClqBaselineConfig`)

Built by `ClqStructure.ToV02Config(settings)` (CLQ inject still loads the legacy file into it). One config governs
current and template; the previous response gets its own (geometry only). Fields: `SheetName`; 10 column letters (incl. `AnswerStabilityColumn`); `ChapterRows`
(`IReadOnlyList<string>` — string, unlike v01's int); `SectionRows` (`"<sectionRow>:<first>-<last>"`,
parsed at RUN by `LayoutParser` → `FormatException` on bad format, caught → `Succeeded:false`; there is
**no `ParsedSections`** computed property; sections derive at run via `LayoutParser`); `AllowedAnswers`; `AllowedStabilityAnswers`;
`DeviationThreshold`; `SeverityOverrides`. `Validate()` runs 13 structural rules (used when CLQ inject loads the
legacy file; strict via `ConfigLoader.Load`). Override-key validation happens later, in `ValidationPipeline.Run`.

**Column map (the K-insert vs v01):**

| role | column |
|---|---|
| text / guidance / previous-answer | D / E / F |
| previous-explanation (config-validated only — no code reads the v02 G; CLQ inject writes the v01 template's G from v02 I/J) | G |
| answer / strengths / weaknesses | H / I / J |
| **answer-stability** (new in v02) | **K** |
| provided-by | **N** (was M in v01) |
| xref-id | **O** (was N in v01) |

### Production values

`configs/clq-v02.json`: sheet `"IT Risk Control Self-Assessment"`; D/E/F/G/H/I/J + K/N/O; chapters at rows
4/51/86/145/177/191/205; 30 sections. Trial workflow node settings: `allowedAnswers "1;2;3;4"`,
`allowedStabilityAnswers "Yes;No"`, `deviationThreshold "2"`, `checkLastYearsAnswerColumn "true"`. Together they equal the legacy
`configs/clq-v02-validation-config.json` field for field (`StructureFileLegacyParityTests`); the legacy file itself
(inject-only) stays pinned by `ClqV02ProductionConfigAssetTests`.

## Profile (`ClqV02Profile.Build(config, previousXrefIdColumn = null, allowedEmptyAnswers = null) → ValidationPipelineProfile<ClqV02Question>`)

- **Record** `ClqV02Question : IAlignmentIdentity` — 23 fields = v01's 18 + `AnswerStability` +
  `AnswerStabilityDvType/Formula/Operator/Formula2`.
- **Layout** via `LayoutParser.Parse(ChapterRows, SectionRows, TextColumn, TextColumn, TextColumn)`.
- **RecordFactory** reads the payload columns (incl. K/N/O); leaves all 8 DV fields null (DvPatcher fills them).
- **DvRoles** (2): answer → **H**, answer-stability → **K**.
- **RunBaseline** closes over a `ClqBaselineRoleMap` whose `AnswerDv*` selectors read the **answer** DV;
  (ids trimmed, see `clq-validation`) reproduces v01's 18 findings exactly (same ids/severities/gating). `previousXrefIdColumn` (the previous structure
  file's XrefId letter) addresses a malformed previous-response key; null = this year's column.
- **Extensions** (2): `RequiredInputCell` + `FrozenConstraintCell`, both `role:"answer-stability"`,
  `allowed` from `config.AllowedStabilityAnswers`, DV from the answer-stability DV fields.
- **Allowed-empty list** (`allowedEmptyAnswers`, the `AllowedEmptyAnswerList.Keys`; bare XrefIds): a listed
  question's blank answer is exempt in the baseline (`answerAllowedBlank`) and its blank answer-stability rating in
  `RequiredInputCell` (`allowedBlank`, missing branch only; a value outside the allowed set is still reported).

## Findings

**Baseline (18):** the CLQ catalogue (`ClqBaselineFindings.All`) — a one-time copy of v01's 18 findings
(ids, default severities, `ValidationCheck` mapping, gating), shared across CLQ versions. Gating preserved verbatim (F-integrity on every Agree row; strengths/weaknesses +
deviation gated on a usable answer; deviation also on previous int-parseable ∈ AllowedAnswers).

**Stability (3, new in v02):**

| Finding id | `ValidationCheck` | default `Evaluation` | fires when | `CellAddresses` |
|---|---|---|---|---|
| `input-cell.answer-stability.missing` | `MissingResponse` | `Error` | K blank — **unconditional per current row** | `K{row}` |
| `input-cell.answer-stability.not-in-allowed-set` | `MissingResponse` | `Fatal` | K present but ∉ `AllowedStabilityAnswers` | `K{row}` |
| `constraint.answer-stability.validation-rule-changed` | `FrozenConstraint` | `Error` | current K-DV differs from template K-DV | `K{row}` |

The string ids are internal routing keys (from `role:"answer-stability"`); they are NOT fields on the
emitted finding — assert on `Check` + `Evaluation` + `CellAddresses` + a `CheckResult` substring. All three
are config-overridable via `SeverityOverrides`. `validation-rule-changed` names both rules (since 2026-12-17): `Data-validation rule at K9 differs from the template.
Expected (template): …. Actual (response): ….` (`DvRuleMessages.RuleChanged`).

## Workflow topology

`workflows/clq-v02-validation-trial.json`: `StaticFileSource ×3` (sources
`trial-workbooks/clq-v02/{clq_current_response,clq_empty_template,clq_previous_response}.xlsx`) →
`ControlLevelQuestionValidation_v02` (structure `configs/clq-v02.json` for both years + the settings above;
→ `clq-v02-validation-report.json`) → `FeedbackChecklistAssembler`
(config `configs/feedback-checklist-assembler-config.json`, shared/version-agnostic →
`clq-v02-feedback-checklist.xlsx`).

## Trial / worked example (`tests/ItrqTool.Integration.Tests/ClqV02/`)

- `ClqV02BaselineFactory.Build(config)` — a fully-consistent trio over the **reused 193-question corpus**
  (the `ClqV01` embedded resource); current/previous `AnswerStability "Yes"`, template null → **zero findings**.
  Derives sections from `LayoutParser` (no `ParsedSections`); parses `ChapterRows` string→int before ordering.
- `ClqV02WorkbookWriter.Write(path, sheet, descriptor, answerDvOverrides?, stabilityDvOverrides?)` — writes
  D/E/F/H/I/J/**K**/**N**/**O**; applies a `"1,2,3,4"` DV on H and a `"Yes,No"` DV on K to every row of every
  workbook (each overridable per-row, current-only, for perturbations).
- Task parameters: `WorksheetStructure/ClqTaskParameters.For("v02")` (production structure file + settings).
- `ClqV02BaselineTests` — zero findings through the task. `ClqV02StabilityPerturbationTests` — exact-set:
  current rows 7/8/9 → `{missing@K7 (Error), not-in-allowed-set@K8 (Fatal), rule-changed@K9 (Error)}`, no extras.
  `ClqV02EndToEndWorkflowTests` — the committed workflow end-to-end → checklist (3 rows: K7/K8/K9, a Fatal).

## Relationship to v01 and the core pattern

v01 also runs on the core (`ClqV01Profile`, column map D/E/F/H/I/J/M/N, no K stability column).
v02 adds the answer-stability extension (K). New *fitting* validators follow the same shape — a per-version record
(`: IAlignmentIdentity`), a config (`: IClqBaselineConfig`), a `…Profile.Build` composing the baseline checks
plus extension primitives, and a thin task. Adding a within-year input column is the cheap path — see the
**auditor-change-runbook** skill and "Implementing an auditor-mandated column change" in `.claude/rules/validation.md`. A
**cross-year-relevant** change (new identity key, a different matching basis) is out of scope → duplicate-and-defer.
