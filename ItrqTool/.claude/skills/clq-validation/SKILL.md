---
name: clq-validation
description: CLQ_v01 validation task (ControlLevelQuestionValidationV01Task, TaskType "ControlLevelQuestionValidation_v01"). Within-year checks (structure, frozen values/constraints, input validity) and cross-year identity checks against the previous-year response. The 18 CLQ findings from ClqBaselineFindings.All plus the chapter/section header stop (SectionHeaderGate) (ids, default severities, ValidationCheck mapping, gating rules), structure file configs/clq-v01.json (ClqStructure, currentStructureFullFilename + previousStructureFullFilename, previous read with its own geometry, in-memory structure gate) and the task-setting node parameters (allowedAnswers, deviationThreshold — absolute whole number, severityOverrides; ClqValidationTaskSettings), the optional allowed-empty answers list (allowedEmptyAnswersFullFilename, AllowedEmptyAnswerList — questions whose answer may be blank), the runtime config ClqV01Config (columns D/E/F/H/I/J/M/N — no K stability column, that is v02's extension; the legacy clq-v01-validation-config.json is read by CLQ inject only), DvPatcher mechanics (one DvRole: answer H), the file-source convention (StaticFileSource now / DynamicFileSource later), the five-node trial workflow topology, and the integration trial (193 real-question trio, 23 seeded findings). Also covers both tasks for a previous year of the other version, ControlLevelQuestionValidation_v02_prev_v01 and _v01_prev_v02 (ClqV01ToV02Lift / ClqV02ToV01Lift). Cross-year matching by XrefId only in every CLQ task (XrefIdOnlyAligner, ValidationPipelineProfile.CrossYearByXrefIdOnly). Load when working on the CLQ_v01 or the cross-version CLQ validation tasks, its config, the alignment engine, the check catalogue, or the trial scenario.
---

# CLQ_v01 — Control-Level-Question validation

`ControlLevelQuestionValidationV01Task` (TaskType `"ControlLevelQuestionValidation_v01"`)
validates a current-year Control-Level-Question response against the empty auditor template
(within-year: structural integrity, frozen values, and frozen constraints) and the previous-year
response (cross-year: question identity). It emits a `ValidationReport` JSON consumed by the
downstream `FeedbackChecklistAssembler`. Built on the version-neutral `ItrqTool.Tasks.QuestionnaireValidation`
core via `ClqV01Profile`; `ValidationPipeline.Run<ClqV01Question>` (with a previous profile: the previous
response is read in its own geometry) wires read → parse → DV-patch → align → `ClqBaselineChecks` → serialize.

## Task contract

| | |
|---|---|
| **TaskType** | `ControlLevelQuestionValidation_v01` |
| **Parameters** | `currentStructureFullFilename` (current response + template) and `previousStructureFullFilename` (previous response): CLQ v01 structure files (absolute, or relative to `AppContext.BaseDirectory` via `ConfigPathResolver`); task settings `allowedAnswers` (required, `;`-separated, e.g. `1;2;3;4`), `deviationThreshold` (required, absolute whole number > 0, e.g. `2`), `checkLastYearsAnswerColumn` (required, `true`/`false`), `severityOverrides` (optional) — see "Structure files and task settings"; optional `requestedDataNotApplicable` — `RequestedData` of every finding (CLQ has no requested-type column; default `N/A`; see the `RequestedData` convention in `clq-validation-v02`); optional `allowedEmptyAnswersFullFilename` (see "Allowed-empty answers") |
| **Input** `currentResponse` | Current-year response workbook path (wired from the file-source task) |
| **Input** `emptyTemplate` | Empty auditor template workbook path (wired from file-source) |
| **Input** `previousResponse` | Previous-year response workbook path (wired from file-source) |
| **Output** `report` | `ValidationReport` JSON (serialized via `ValidationReportSerializer`) |

**`Succeeded:false`** is emitted ONLY for missing/invalid parameters (one `Invalid task parameter(s): …`
message; an unknown `severityOverrides` id is reported the same way once the catalogue is assembled), missing
inputs/files, an invalid structure file (`Structure file error (<path>): …`), a schema asset error, or an
unexpected exception (e.g. a missing sheet). A `Fatal` finding is data in the report — it does NOT fail the
task. Ctor injects `IExcelStructureReader` + `IEnumerable<ISchemaVerificationStrategy>` + `ILogger<…>`. A node
that still names the old `configurationFullFilename` gets the plain missing-parameter error (no special case,
like GD/RLQ).

## Structure files and task settings

**Structure lives in one file per CLQ version and reference year; task settings live on the workflow node**
(the GD/RLQ model, since 2026-12-17). `configs/clq-v01.json` (`QuestionnaireStructure/ClqStructure`, loaded by
`ClqStructureLoader.Load(json, "v01")`; format in the `identity-check` skill, which shares the files) states the
sheet, header row, each role's letter + header (strengths/weaknesses headers in row 3), the chapters and the
sections. `ClqStructure.ToV01Config(settings)` maps a file plus the settings to the unchanged `ClqV01Config`
(profile, parser, patcher and checks are unchanged); `ToWorksheetSchema()` feeds the structure gate (one
`InMemoryWorksheetStructureMediator` per file).

- Task settings: `QuestionnaireValidation/Config/ClqValidationTaskSettings.TryParse(parameters, withStability: false)`
  — `allowedAnswers` (required; `;`-separated, trimmed, no empty entries, order kept: the
  `answer-not-in-allowed-set` message lists them), `deviationThreshold` (required; invariant whole number > 0 — an
  ABSOLUTE difference, unlike the GD/RLQ relative fraction), `severityOverrides` (optional, `id=Severity;…`).
  `checkLastYearsAnswerColumn` (required, `true`/`false`, any letter case): compare F with the previous workbook's answer or not.
  `allowedStabilityAnswers` (v02's), `materialChangeExplanationTriggers` and `deviationMinimumValue` (GD/RLQ's) are
  rejected: `… is not used by this task; remove it.` Any other unknown name is rejected too (`KnownParameters`, 2026-12-28).
  Every problem is reported in one message.
- **Allowed answers are node parameters** (user decision 2026-12-17; may be replaced later). Deriving them from the
  template's answer DV, as GD/RLQ do for the material-change vocabulary, would change the shipped findings (VCP)
  and needs its own PO decision.
- **Two files:** the previous response is gated, read, parsed and DV-patched with `previousStructureFullFilename`
  (its own letters, rows, headers and sheet name; same role set, because both load as v01) through the
  `ValidationPipeline.Run` overload with a `previousProfile`; current and template use
  `currentStructureFullFilename`. Naming one file twice is the single-file behaviour. Alignment and every check use
  the current profile and the node's settings (the previous answer is judged against the same `allowedAnswers`,
  as with the legacy single config). A malformed previous key is reported at the previous file's XrefId column
  (`ClqBaselineChecks.Run(…, previousXrefIdColumn)`, via `ClqV01Profile.Build(config, previousXrefIdColumn)`).
- **Chapter and section names stop the run** (user decision 2026-12-28; not checked before): after the structure gate, every
  declared chapter and section row of all three workbooks is compared with its `expectedName`, each workbook with its own
  structure file (`SectionHeaderGate`; an empty row counts, extra spaces don't). A mismatch gives one Fatal
  `structure.section-header-mismatch` per header (`Chapter header in the current response at D51 is '…'; expected '…'. …`),
  `Halted=true`, and nothing else runs; the allowed-empty list isn't checked then. A severity override changes the
  severity, not the stop. The id is a descriptor of the profile, not part of `ClqBaselineFindings.All`.
- **A row with an XrefId but no question text is a question** (user decision 2026-12-28; skipped before, so the question was
  reported as absent and its answer not checked): `ValidationPipelineProfile.QuestionIdColumn` →
  `QuestionParser.Parse(…, idColumn)`, set by the CLQ validation profiles only (inject doesn't use it). It is reported as
  a changed question text and named by the template's number and text; all other checks run.
- **Spaces around an XrefId are ignored** (`ClqV0xProfile.NormalizeXref`, since 2026-12-30, as in RLQ and GD), in all three
  workbooks: `"Q001 "` joins with `Q001`, and both in one workbook are a duplicate. The identity check still compares the ids
  as they are written, so it names such an id of a template.

**Legacy, inject-only:** `configs/clq-v01-validation-config.json` and `schemas/clq-v01.structure.json` are no longer
read by CLQ validation; CLQ inject still reads them (see `inject-tasks`) — do not delete or edit them.
`StructureFileLegacyParityTests` pin that the structure file plus the legacy settings equal the legacy config field
for field (and that the trial workflow's settings are the legacy ones); `ClqV01ProductionConfigAssetTests` still pin
the legacy config.

## Previous year of the other version — `_v02_prev_v01` and `_v01_prev_v02`

`ControlLevelQuestionValidationV02PrevV01Task` (`ControlLevelQuestionValidation_v02_prev_v01`) and
`ControlLevelQuestionValidationV01PrevV02Task` (`ControlLevelQuestionValidation_v01_prev_v02`) are the v02 / v01 task for
a previous response in the other version's layout (cf. RLQ's and GD's `_v02_prev_v01`). Same parameters, inputs, output,
profile and finding ids as the same-version task of the CURRENT version. Differences:

| | `_v02_prev_v01` | `_v01_prev_v02` |
|---|---|---|
| Current response + template / previous response | v02 / v01 | v01 / v02 |
| `currentStructureFullFilename` / `previousStructureFullFilename` | `clq-v02.json` / `clq-v01.json` | `clq-v01.json` / `clq-v02.json` |
| `allowedStabilityAnswers` | required | rejected |
| Allowed-empty list | `clq` / `v02` | `clq` / `v01` |
| Lift of the previous response | `ClqV01ToV02Lift` (stability null) | `ClqV02ToV01Lift` (stability dropped) |
| Malformed previous key reported at | N | O |

- A structure file of the other version is refused in either parameter. One mediator holds both schemas for the gate.
- Each workbook is read, parsed and DV-patched with its own version's profile; the previous is then lifted. The run enters
  at `ValidationPipeline.RunFromParsed`, after the header stop. Malformed keys do not halt it, as in the other CLQ tasks.
- Cross-year matching is by XrefId only, as in every CLQ task (see "Cross-year identity").
- Last year's answer-stability ratings are not used: no cross-year stability comparison, as in v02.
- **Known limits:** (1) there is no CLQ inject v01→v02; if nothing else fills F ("Last Year's Answer"), `_v02_prev_v01`
  reports previous-answer-altered for every question answered last year: set `checkLastYearsAnswerColumn` to `false`. (2) rows the CLQ inject
  v02→v01 left untouched as ambiguous get previous-answer-altered from `_v01_prev_v02` (see "Cross-year identity").
- Trial workflows `workflows/clq-v02-prev-v01-validation-trial.json` and `clq-v01-prev-v02-validation-trial.json`. Tests:
  `ControlLevelQuestionValidationCrossVersion/`, `XrefIdOnlyAlignerTests` (Tasks) and `ClqV0xCrossVersion/` (Integration: exact
  sets over the 193-question baselines in both directions, and both trial workflows end to end).

## Allowed-empty answers (optional)

The same list as GD's and RLQ's (`AllowedEmptyAnswerList`, `QuestionnaireValidation/Config/`; see `gd-validation`):
the optional parameter `allowedEmptyAnswersFullFilename` names a file mirroring the CURRENT structure file
(`{ "questionnaire": "clq", "version": "v01", "allowedEmptyAnswers": [ { "answer": "<XrefId>", "reason": "…" } ] }`).

- A CLQ question has one answer, so its key is the bare **XrefId**; `qid:answerId` loads but never matches, so it
  fails the template check.
- Effect: a listed question's blank answer (H) gives no `input-cell.answer-missing` (`ClqBaselineChecks.Run`
  optional `answerAllowedBlank`, passed by `ClqV0xProfile.Build(config, previousXrefIdColumn, allowedEmptyAnswers)`).
  A blank answer is never usable, so strengths/weaknesses, deviation and previous-answer-unusable are skipped as for
  any blank answer; previous-answer-altered (F) still runs. A filled answer outside `allowedAnswers` is still
  reported. v02 also exempts the blank answer-stability rating (see `clq-validation-v02`). No new finding id.
- Every listed key must be an XrefId of the empty template, else `Succeeded:false` ("Allowed-empty answers file
  error (…): not in the empty template: …"). `ValidationPipeline.Run` parses the template itself, so the task parses
  it once more for its keys (only when the list is given; those parse messages are discarded). The check is skipped
  on a structure-gate mismatch or a blank/duplicated template XrefId.
- Parameter absent → identical to the shipped behaviour.
- Tests: `ClqBaselineChecksTests` (answerAllowedBlank), `ClqValidationTaskTests` (both tasks: blank listed answer,
  missing file, wrong questionnaire/version, key not in template, malformed template key),
  `ClqV02/ClqAllowedEmptyAnswersPerturbationTests` (both tasks, production trio, exact set: listed blank answer
  (+ v02 stability) silent, unlisted blank answer reported, listed answer outside the allowed set reported; unknown key
  fails the task).

## Runtime config (`ClqV01Config`)

Built by `ClqStructure.ToV01Config(settings)` — no longer loaded from a file by validation (CLQ inject still loads
the legacy file into it). One config governs current and template; the previous response gets its own (geometry only).

| Field | Type | Meaning |
|---|---|---|
| `SheetName` | string | Sheet to read in all three workbooks |
| `TextColumn` | string | Column letter for question text / D by default in production |
| `GuidanceColumn` | string | Guidance column / E |
| `PreviousAnswerColumn` | string | Injected prior-year answer (frozen) / F |
| `AnswerColumn` | string | Current-year answer (input) / H |
| `StrengthsColumn` | string | Strengths narrative / I |
| `WeaknessesColumn` | string | Weaknesses narrative / J |
| `ProvidedByColumn` | string | Responding org unit / M |
| `XrefIdColumn` | string | Cross-reference identity key / N |
| `ChapterRows` | `int[]` | Row numbers of chapter-header rows |
| `SectionRows` | `string[]` | Section definitions — see format below |
| `AllowedAnswers` | `string[]` | Valid answer values (ordinal comparison) |
| `DeviationThreshold` | int | Minimum `|current − previous|` to flag deviation (must be > 0) |
| `SeverityOverrides` | `dict<string, FindingEvaluation>` | Per finding-id severity override; all keys must be valid finding-ids |

**`SectionRows` format:** `"<sectionRow>:<firstQuestionRow>-<lastQuestionRow>"` — same format as
the CLQ-diff config. `sectionRow` must be a positive integer; `firstQuestionRow > sectionRow`;
`lastQuestionRow ≥ firstQuestionRow`. `ToV01Config` writes the structure file's sections in this format
(already validated by the structure loader).

**Legacy file load** (CLQ inject only) via `ConfigLoader.Load<ClqV01Config>(json, c => c.Validate())`
(strict: `UnmappedMemberHandling.Disallow`, blank column letters, empty `AllowedAnswers`, non-positive
`DeviationThreshold` fail — all errors collected before throwing `ConfigException`). Severity-override-key errors
surface inside `ValidationPipeline.Run`.

### Production values

`configs/clq-v01.json`: sheet `"IT Risk Control Self-Assessment"`, columns D/E/F/H/I/J/M/N as above,
7 chapter rows `[4, 51, 86, 145, 177, 191, 205]`, 30 section ranges. Trial workflow node settings:
`allowedAnswers "1;2;3;4"`, `deviationThreshold "2"`, `checkLastYearsAnswerColumn "true"`, no `severityOverrides` (= the legacy config's
values, which have no such switch).

## The 18 findings

Every finding is identified by a finding-id string from `ClqBaselineFindings.All` (the shared CLQ
catalogue, also used by v02). Default severities may be overridden per finding-id in `SeverityOverrides`.

### Malformed keys (across all three workbooks)

| Finding id | Id | Default | Check | Meaning |
|---|---|---|---|---|
| `structure.xrefid-empty-or-duplicated` | `structure.xrefid-empty-or-duplicated` | **Fatal** | Structure | Identity key in a question row is blank or duplicated within its workbook; the question cannot be reliably matched |

Emitted once per malformed key. All dependent checks for that current row are skipped (`NotEvaluatedMalformedKey`).

### Within-year: structure (template vs response)

| Finding id | Default | Check | Meaning |
|---|---|---|---|
| `structure.question-removed` | Error | Structure | Template question (by identity key) absent from response |
| `structure.question-added` | Error | Structure | Response question absent from template; row not declared by template |
| `structure.question-row-shifted` | Error | Structure | Matched by identity key but on a different row than the template |
| `structure.number-format-unrecognized` | Warning | Structure | Question-number prefix is not a recognised two-level form (e.g. `1.2)`) |

### Within-year: frozen values

| Finding id | Default | Check | Meaning |
|---|---|---|---|
| `static-cell.reference-text-altered` | Warning | FrozenValue | Frozen text (question text, guidance, chapter, section, identity-key text) differs from template; one finding lists all differing fields |
| `static-cell.previous-answer-altered` | Information (Warning before 2026-12-22) | FrozenValue | Only with `checkLastYearsAnswerColumn` = `true`. Col-F injected prior answer differs from prior year's actual answer (col H of previous workbook) |

**Gating — `static-cell.previous-answer-altered`:** switched by the mandatory node parameter `checkLastYearsAnswerColumn`
(`true`/`false`, user decision 2026-12-22; named after the column, as "previous answer" also means the previous workbook's).
Switched on, it runs on **every Agree row**, independently of whether the
current-year answer is filled in or valid. It is a frozen-value check on col F, not an input-validity
check.

### Within-year: frozen constraint

| Finding id | Default | Check | Meaning |
|---|---|---|---|
| `constraint.answer-validation-rule-changed` | Error | FrozenConstraint | Answer-cell DV rule differs from template (compared via `DvComparer.IsDvChangedFull`) |

Message (since 2026-12-17, both CLQ versions): `Answer-cell data-validation rule at H68 differs from the template. Expected (template): …. Actual (response): ….` (`DvRuleMessages.RuleChanged`, `subject` = `Answer-cell data-validation rule`).

### Input validity (current answer)

All three of these are **gated on the question being structurally joined** (`JoinedByXrefId` or
`AddedInResponse`) — not on a malformed key.

| Finding id | Default | Check | Meaning |
|---|---|---|---|
| `input-cell.answer-missing` | Error | MissingResponse | Answer cell empty |
| `input-cell.answer-not-in-allowed-set` | **Fatal** | MissingResponse | Answer present but not in `AllowedAnswers`; blocks strengths/weaknesses/deviation checks for this row |
| `input-cell.strengths-missing` | Error | MissingResponse | Answer requires strengths but col-I cell empty |
| `input-cell.weaknesses-missing` | Error | MissingResponse | Answer requires weaknesses but col-J cell empty |

**Gating — strengths/weaknesses:** gated on `answerUsable` (answer ∈ `AllowedAnswers` and
non-empty). The I/J matrix (production config `["1","2","3","4"]`):
- Answer `"1"`: strengths required, weaknesses not required
- Answer `"2"` or `"3"`: both required
- Answer `"4"`: weaknesses required, strengths not required

### Cross-year identity

**By XrefId only, in all four CLQ tasks** (PO decision 2026-12-21; until then v01 and v02 matched by key and wording).
`ClqV0xProfile` sets `ValidationPipelineProfile.CrossYearByXrefIdOnly`, so `RunFromParsed` aligns with `XrefIdOnlyAligner`
(core `Alignment/`): the XrefId exists in the previous year → `Agree` with that question whatever the wording, so
previous-answer-altered (F-integrity), deviation and previous-answer-unusable run; else `Neither`. Consequences:

- The three wording-based findings (Cases 2-4 below) **no longer occur**. Their ids stay in the catalogue, so
  `severityOverrides` naming them still load, and `ClqBaselineChecks` keeps the cases.
- A unit's own rewording or id change is still reported against the template (`reference-text-altered`,
  `question-added` / `question-removed`). Whether an id still means the same question as last year is the identity check's
  concern (`identity-check`).
- The engine's similarity matrix (all wordings against all, formerly nearly all of a CLQ run's time) is not computed.
- CLQ **inject** still matches by key and wording (`CrossFormatAligner`): a row it leaves untouched as ambiguous has an
  empty F, which validation reports as previous-answer-altered.

| Finding id | Default | Check | Case | Meaning |
|---|---|---|---|---|
| `cross-year.xrefid-conflict` | Error | Structure | Case 2 (no longer occurs) | Key points to previous row A but text confidently matches previous row B (A≠B); human must verify |
| `cross-year.new-xrefid-resembles-previous` | Warning | Structure | Case 3 (no longer occurs) | New key absent from previous year, but a textual twin exists; may be a rescope or a mistyped key |
| `cross-year.same-xrefid-text-diverged` | Warning | Structure | Case 4 (no longer occurs) | Same key as a previous question, text diverged below match threshold, and the response's text also differs from the template's (or the question is not in the template); may be a heavy rewrite or a reused key |
| `cross-year.no-previous-baseline` | Information | Structure | Case 5 | The previous year has no question with this XrefId; ordinary new question |
| `cross-year.answer-deviation` | Information | Deviation | Case 1 (Agree) | `|current − previous| ≥ DeviationThreshold`; displayed as `prevValue → curValue`. Information since 2026-12-17 (PO decision; was Warning), like GD/RLQ; CLQ keeps this absolute-difference message (GD/RLQ use `DeviationMessages`) |
| `cross-year.previous-answer-unusable` | Information | Deviation | Case 1 (Agree) | Confident match exists and current answer is usable, but previous answer is empty or not in allowed set → deviation cannot be evaluated |

**Gating — deviation:** gated on `answerUsable` (current) AND previous answer being
int-parseable AND ∈ `AllowedAnswers`. If usable, deviation fires only when
`Math.Abs(cur − prev) >= DeviationThreshold`.

**Gating — `cross-year.previous-answer-unusable`:** only reached when `answerUsable` is true AND the matched
previous answer is unusable.

## DV patching (DvPatcher)

`ClqV01Profile` declares one `DvRole`: `"answer"` → column H. `DvPatcher` re-reads the
answer-column DV from `IExcelStructureReader.ReadCells` (address-driven, range
`{AnswerColumn}{firstRow}:{AnswerColumn}{lastRow}`). This is required because `ReadRows`/`CellsUsed`
skips blank cells, so blank template H cells that carry a DV-list rule would otherwise have null DV.
Applied to all three workbooks before alignment, via `ValidationPipeline.Run` (the previous response at
its own file's answer column).

## File-source convention

Internal-format workflows begin with a file-source task that copies the source workbook into the
workflow's working directory as its `output` file; downstream tasks receive that copy's path through
the normal input wiring. Two implementations exist: `StaticFileSource` (source given by the
`sourcePath` parameter, relative paths resolved against `AppContext.BaseDirectory`) and
`SelectFileFromFolderSource` (picks the file from a folder by extension, name order and rank; may keep
the picked name via `[[fileNameInclExt]]`; see the `file-tasks` skill). A future `DynamicFileSource` (file-picker dialog, source
chosen at runtime) will carry the **same output
contract** — the chosen file, copied to the `output` file in the working directory. The swap is a
pure rewiring of the three file-source nodes with zero changes to
`ControlLevelQuestionValidationV01Task`. The validation task always receives its
three workbooks via wired inputs, never via a hardcoded path.

## Workflow topology

```
load-current-response  (StaticFileSource → clq_current_response.xlsx)   ──┐
load-empty-template    (StaticFileSource → clq_empty_template.xlsx)      ──┤→ validate (ControlLevelQuestionValidation_v01) → assemble (FeedbackChecklistAssembler)
load-previous-response (StaticFileSource → clq_previous_response.xlsx)  ──┘
```

The assembler receives `validate.report` on input key `findings01` and produces the feedback
checklist as an **`.xlsx`** workbook via `ClosedXmlFeedbackChecklistWriter` (not HTML). Its config
(`configs/feedback-checklist-assembler-config.json`) points to
`templates/feedback-checklist-template.xlsx` and maps the nine `ChecklistColumn` fields to columns
A–I of the "Checklist" sheet.

Committed workflow file: `workflows/clq-v01-validation-trial.json` (the validate node names
`configs/clq-v01.json` as both structure files, plus `allowedAnswers "1;2;3;4"`, `deviationThreshold "2"` and `checkLastYearsAnswerColumn "true"`).

## Trial / worked example

Integration tests in `tests/ItrqTool.Integration.Tests/ClqV01/`:

- **Task parameters:** `WorksheetStructure/ClqTaskParameters.For("v0x")` — the production structure file for both
  years plus the production settings. The fixture factories still lay workbooks out from the legacy config
  (identical by `StructureFileLegacyParityTests`).
- **`ClqV01PreviousStructurePerturbationTests`** — the previous workbook gets a row inserted above the last chapter
  (rows 205+ move down one) and a changed xrefId header; read with its own structure file, exactly one deviation
  (`H208`, `4 → 2`; the last question of its section) is reported; read with the current file, the gate fails and the
  question lands on a section header row, so the deviation is missed.
- **`ClqV01BaselineFactory`** builds a zero-findings trio from the config structure, using 193
  **real audit question texts** loaded from the embedded resource
  `ClqV01/clq-v01-trial-questions.txt`. Texts are globally distinct so the cross-year Hungarian
  assignment is unambiguous (no ties for the matcher to break).
- **`ClqV01TrialScenario`** applies perturbations to the baseline: 10 local rows (11 findings
  covering all input-validity and within-year checks) plus 6 structural rows (12 findings covering the
  cross-year identity outcomes) → **23 findings total**. The rows that prove matching by
  XrefId only: R130 (new key, known wording → no baseline), R161 (auditor rewording → deviation at `H161`), R179 (its key
  belonged to another question last year → compared with that one, deviation at `H179`).
- **`ClqV01TrialTests.FullScenario_TenLocalPlusSixStructuralRows_ExactFindings_NoExtras`** runs the
  task directly and asserts the exact finding set (no extras, no missing).
- **`ClqV01EndToEndWorkflowTests.TrialWorkflow_FullScenario_WorkflowSucceedsAndChecklistHasFindings`**
  runs the committed trial workflow through the full engine (all five tasks) and asserts the
  workflow succeeds, the checklist XLSX is produced, and findings (including H23 `MissingResponse`
  and at least one `Fatal`) flow through to the checklist. Trial artifacts emitted to
  `trial-output/clq-v01/` (git-ignored) for human inspection.
