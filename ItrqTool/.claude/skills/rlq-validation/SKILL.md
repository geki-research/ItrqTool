---
name: rlq-validation
description: RLQ validation tasks — RiskLevelQuestionValidationV01Task (TaskType "RiskLevelQuestionValidation_v01") and RiskLevelQuestionValidationV02Task (TaskType "RiskLevelQuestionValidation_v02") and RiskLevelQuestionValidationV02PrevV01Task (TaskType "RiskLevelQuestionValidation_v02_prev_v01": v02 current/template, v01 previous lifted by RlqV01ToV02Lift), all matching questions across years by XrefId only (XrefIdOnlyAligner) and all on the version-neutral QuestionnaireValidation core but with a BESPOKE multi-row parser (XrefId-grouped, merged once-per-question cells) run via ValidationPipeline.RunFromParsedGated (identity-integrity gate, HaltOnMalformedKeys). Within-year checks (structure, frozen constraints, input presence, DV conformance) plus cross-year answer deviation and per-row explanation completeness. Finding catalogue is 16 (v01) / 19 (v02), including the section header stop (SectionHeaderGate) and the changed auditor texts (QuestionTextAlteredCell: question text, number, guidance, requested format, requested explanation); v02 adds Rule 1 ConditionalRequirement on column M (trigger = L material-change) and Rule 2 ConfiguredTriggerInDvList on L. Column maps: v01 C/D/E/F/G/H/I/J/K/L + ProvidedBy O / XrefId Q; v02 same C–L + HowExplanation M + ProvidedBy P / XrefId R. DvRoles answer→H, material-change→L. Sections only, no chapters. Configured like GD: structure files configs/rlq-v01.json / rlq-v02.json (RlqStructure, currentStructureFullFilename + previousStructureFullFilename, in-memory structure gate, previous read with its own geometry, malformed previous keys at the previous xref column) plus node parameters deviationThreshold (relative fraction), materialChangeExplanationTriggers (v02), severityOverrides (ValidationTaskSettings), the optional allowed-empty answers list (allowedEmptyAnswersFullFilename, AllowedEmptyAnswerList — questions whose H/L may be blank), the optional consistency rules between numeric answers (consistencyRulesFullFilename; configs/rlq-v0x-consistency-rules.json; format in gd-validation); the legacy rlq-v0x-validation-config.json files are read by RLQ inject only. Load when working on the RLQ validation tasks, their structure files or parameters, the multi-row parser, the finding catalogue, the two v02 checks, or the trial scenarios. See the RLQ inject pointer section (and the inject-tasks skill) for the VCP-frozen v01→v02 injectors, incl. the ED variant.
---

# RLQ — Risk-Level-Question validation (v01, v02, and v02 with a v01 previous year)

`RiskLevelQuestionValidationV01Task` (TaskType `"RiskLevelQuestionValidation_v01"`) and
`RiskLevelQuestionValidationV02Task` (TaskType `"RiskLevelQuestionValidation_v02"`, both namespace
`ItrqTool.Tasks`) validate a current-year Risk-Level-Question response against the empty auditor template
(within-year) and the previous-year response (cross-year), emitting a `ValidationReport` JSON consumed by
`FeedbackChecklistAssembler`. A third task, `RiskLevelQuestionValidation_v02_prev_v01`, validates a v02 response
against a v01 previous year; it is the v02 task except for what "v02 with a v01 previous year" below states.
All run on the version-neutral `ItrqTool.Tasks.QuestionnaireValidation` core
(the same core as the CLQ validators — see the `clq-validation` / `clq-validation-v02` skills) but with two
RLQ-specific divergences:

- **Multi-row questions.** An RLQ question spans one OR MORE contiguous sheet rows, so RLQ does NOT use the
  shared single-row `QuestionParser`. Each version has a bespoke `RlqV0xQuestionParser` and the task runs
  the IO-free align-and-check half via **`ValidationPipeline.RunFromParsedGated`** (NOT `Run` /
  `RunFromParsed`) after its own read → parse → DV-patch.
- **Cross-year matching by XrefId only** — see the section of that name.
- **Identity-integrity gate.** RLQ opts into the gate: `HaltOnMalformedKeys: true` with
  `IdentityGateCheck = new MalformedKeyCheck<…>(config.XrefIdColumn)`. A blank/duplicate XrefId in any
  workbook yields ONLY the gate's Fatal finding plus `Halted=true`, before any other check runs.

Sections only — RLQ has no chapters. The findings are wired through the core's declarative extension
primitives; there is no `ClqBaselineChecks` call (the profile's `RunBaseline` returns an empty list).

## Task contract

| | |
|---|---|
| **TaskType** | `RiskLevelQuestionValidation_v01` / `RiskLevelQuestionValidation_v02` |
| **Parameters** | `currentStructureFullFilename` (current response + template) and `previousStructureFullFilename` (previous response): RLQ structure files of the task's version (absolute, or relative to `AppContext.BaseDirectory` via `ConfigPathResolver`); task settings `deviationThreshold` (required), `deviationMinimumValue` (optional, default 0), `materialChangeExplanationTriggers` (v02 only, required there), `severityOverrides` (optional); optional `allowedEmptyAnswersFullFilename` (see "Allowed-empty answers") and `consistencyRulesFullFilename` (see "Consistency rules") |
| **Input** `currentResponse` | Current-year response workbook |
| **Input** `emptyTemplate` | Empty auditor template workbook |
| **Input** `previousResponse` | Previous-year response workbook |
| **Output** `report` | `ValidationReport` JSON (via `ValidationReportSerializer`) |

`Succeeded:false` ONLY for missing/invalid parameters (one `Invalid task parameter(s): …` message; an unknown
`severityOverrides` id is reported the same way once the catalogue is assembled), missing inputs/files, an
invalid structure file (`Structure file error (<path>): …`), a schema asset error, or an unexpected
exception (e.g. a missing sheet). A finding — including a `Fatal` — is data in the report; it does NOT fail
the task. Ctor injects `IExcelStructureReader` + `IEnumerable<ISchemaVerificationStrategy>` + `ILogger<…>`.
On a gate halt the report carries `Halted=true`; on a normal run the serializer omits the key (`bool?` null)
so the report stays byte-identical. A node that still names the old `configurationFullFilename` gets the
plain missing-parameter error (no special case, like GD).

## Structure files and task settings

**Structure lives in one file per RLQ version and reference year; task settings live on the workflow node**
(the GD model — see `gd-validation`). `configs/rlq-v01.json` / `configs/rlq-v02.json`
(`QuestionnaireStructure/RlqStructure`, loaded by `RlqStructureLoader.Load(json, "v0x", ["rlq"])` — an
`rlq-ed` file is refused by name: RLQ-ED has no validation task) state the sheet, header row, each role's
letter + row-2 header, and the sections (`headerRow`, `firstDataRow`, `lastDataRow`, `expectedName`). The
format and its rules are documented in the `identity-check` skill, which shares the files. `ToV01Config` /
`ToV02Config` map a file plus the settings to the unchanged `RlqV01Config` / `RlqV02Config` (parser,
profile, patcher and checks are unchanged); `ToWorksheetSchema()` feeds the structure gate.

- **Section names stop the run** when a header row differs from its `expectedName` (user decision 2026-12-28; not checked
  before), see "Section header stop".
- Task settings: `QuestionnaireValidation/Config/ValidationTaskSettings` (shared with GD) — `deviationThreshold`
  (invariant decimal, finite, ≥ 0: a **relative fraction**, `0.25` = 25 %: a confidently-matched answer whose
  value moved by `|cur − prev| / |prev|` ≥ the fraction is flagged; WholeNumber/Decimal answers only;
  `prev == 0` skipped), `deviationMinimumValue` (optional, invariant decimal, finite, ≥ 0, default 0: the
  deviation is checked only when `max(|cur|, |prev|)` ≥ the minimum, so small numbers such as 2 → 4 are not
  flagged; `CrossYearDeviationCell` `minimumValue`), `materialChangeExplanationTriggers` (v02; `;`-separated, e.g. `"Yes"`; rejected on
  v01), `severityOverrides` (`"id=Severity;…"`); optional `requestedDataNotApplicable` (read by the task via
  `RequestedDataParameter`, default `N/A`): `RequestedData` of findings not about one question (malformed key,
  worksheet structure, v02 trigger-not-in-DV-list). Question findings carry the question's requested type (F);
  explanation-incomplete findings carry F and the row's requested explanation (I) on two lines. See the
  `RequestedData` convention in `clq-validation-v02`.
- **Two files, like GD:** the previous response is gated, parsed and DV-patched with
  `previousStructureFullFilename` (its own letters, rows, headers and sheet name; same role set, because both
  load as the task's version); current and template use `currentStructureFullFilename`. Naming one file
  twice is the single-file behaviour. Both files share SchemaRef rlq/v0x, so the gate runs two
  `InMemoryWorksheetStructureMediator`s (current + template, then previous: same finding order as one
  gate). A malformed previous key is reported at the previous file's XrefId column (core
  `MalformedKeyCheck` with `previousColumn`, via `RlqV0xProfile.Build(config, previousXrefIdColumn)`).
  Read with the current file instead, a shifted previous layout loses its cross-year checks —
  `RlqV01PreviousStructurePerturbationTests` pins both.
- The v02 task's previous year is **v02** (its shipped contract); for a v01 previous year use
  `RiskLevelQuestionValidation_v02_prev_v01` (next section).

## Cross-year matching — by XrefId only (all three tasks)

PO decision 2026-12-21: `XrefIdOnlyAligner` (core `Alignment/`) takes `AlignmentEngine`'s within-year result and sets
the cross-year outcome itself: id in the previous year → Agree whatever the wording, else Neither. So
`cross-year.answer-deviation` runs for every id both years have. `RlqV0xProfile` sets
`ValidationPipelineProfile.CrossYearByXrefIdOnly` (as CLQ does). `_v02_prev_v01` had this from the start; `_v01` and
`_v02` used the engine's text-and-key matching until then and skipped the deviation without any finding when the two
disagreed (`XrefIdConflict`: similar questions reworded or swapped, one wording used twice;
`SameXrefIdTextDiverged`: question text rewritten in the response). An intended change of their findings.

- Ids swapped in the response: each answer is compared with the other question's previous answer; the swap itself is
  reported by `structure.question-row-shifted`, and both texts by `static-cell.reference-text-altered`, since each id now
  stands beside the other question's text (`RlqV01StructurePerturbationTests`).
- A question text edited in the response is reported against the template (`static-cell.reference-text-altered`), and the
  answer is still compared with last year's. RLQ has no finding for an id that is new this year.
- Whether an id still means the same question is the identity check's concern (it compares the empty templates).
- Exact sets: `RlqV01/RlqCrossYearByXrefIdPerturbationTests` (v01 and v02), `RlqV02PrevV01/`.

## v02 with a v01 previous year — `RiskLevelQuestionValidation_v02_prev_v01`

`RiskLevelQuestionValidationV02PrevV01Task` (cf. GD's `_v02_prev_v01`): current response + empty template v02,
previous response v01. Same parameters, inputs, output, profile (`RlqV02Profile`), 19 finding ids and messages
as the v02 task. Differences:

- `previousStructureFullFilename` must be a **v01** file (`configs/rlq-v01.json`); a v02 file is refused. The
  allowed-empty list mirrors the current file (`rlq` / `v02`). One mediator holds both schemas for the gate.
- The previous response is parsed and DV-patched with the v01 parser and profile, then lifted into v02 records
  (`RlqV01ToV02Lift`: lossless, native H value included, HowExplanation = null). A malformed previous key is
  reported at the v01 XrefId column (Q).
- The task aligns itself, through `RlqV02IdAligner` (a typed wrapper of `XrefIdOnlyAligner`), and enters at
  `ValidationPipeline.RunFromAlignedGated`.
- Standard RLQ only; `rlq-ed` files are refused, as in the other two tasks.
- Trial workflow `workflows/rlq-v02-prev-v01-validation-trial.json`; tests: `RlqV01ToV02LiftTests`,
  `RlqV02IdAlignerTests`, `RiskLevelQuestionValidationV02PrevV01TaskTests` (Tasks) and `RlqV02PrevV01/`
  (Integration: exact sets on v02 + v01 fixtures, and the committed trial workflow end to end).

## Allowed-empty answers (optional)

The same list as GD's (see `gd-validation`): the optional parameter `allowedEmptyAnswersFullFilename` names an
`AllowedEmptyAnswerList` file (`QuestionnaireValidation/Config/`, shared with GD and CLQ; resolved like the structure
files), mirroring the CURRENT structure file:

```json
{ "questionnaire": "rlq", "version": "v02",
  "allowedEmptyAnswers": [ { "answer": "R-SEC-05", "reason": "calculated from other answers" } ] }
```

- An RLQ question has one answer, so its key is the bare **XrefId**. The GD grammar is kept (`qid:answerId`
  loads) but never matches an RLQ template key, so such an entry fails the template check. Strict load
  (questionnaire `rlq`, the task's version, `allowedEmptyAnswers` required, no duplicates), all errors collected.
- Effect: for a listed question, a blank **H** (`input-cell.answer.missing`) and a blank **L**
  (`input-cell.material-change.missing`) are not reported (core `RequiredInputCellAnyValue`, optional
  `allowedBlank` predicate, passed by `RlqV0xProfile.Build(config, previousXrefIdColumn, allowedEmptyAnswers)`).
  While **H** is blank, the question's requested explanations (**K**, `input-cell.explanation.incomplete`) are not
  required either (`AllowedEmptyAnswerList.IsAllowedBlank` in the profile's explanation selector). Once H is
  filled, they are. v02's M-required-by-L rule is not exempted. No new finding id.
- Every listed key must be an XrefId of the parsed empty template, else `Succeeded:false`
  ("Allowed-empty answers file error (…): not in the empty template: …"). The check is skipped when the run
  can't trust the template (structure-gate mismatch, or a blank or duplicated template XrefId — the gate then
  reports the Fatal).
- Parameter absent → identical to the shipped behaviour.

**Legacy, inject-only:** `configs/rlq-v0x-validation-config.json` and `schemas/rlq-v0x.structure.json` are no
longer read by RLQ validation; RLQ and RLQ-ED inject still read them (see `inject-tasks`) — do not delete or
edit them. `StructureFileLegacyParityTests` pin that the structure files plus the legacy settings equal the
legacy configs and schemas string for string, and `RlqV0xProductionConfigAssetTests` still pin the legacy
configs.

**Column maps (source-pinned — the letters are version-specific):**

| role | v01 | v02 |
|---|---|---|
| QuestionNumber | C | C |
| Text (dual: section-name + question-text) | D | D |
| Guidance | E | E |
| RequestedType | F | F |
| PreviousAnswer | G | G |
| Answer | H | H |
| RequestedExplanation | I | I |
| PreviousExplanation | J | J |
| CurrentExplanation | K | K |
| MaterialChange | L | L |
| **HowExplanation** (new in v02) | — | **M** |
| ProvidedBy | **O** | **P** |
| XrefId | **Q** | **R** |

Production sections (both versions): header rows 3 / 22 / 43 / 59, questions 4–21 / 23–42 / 44–58 / 60–71.

## Consistency rules (optional)

Rules between numeric answers of the current response, e.g. question 8 (`R-SY-07`) ≥ 8a (`R-SY-07-01`): optional
parameter `consistencyRulesFullFilename`, all three RLQ tasks. Format, findings and tests are the same as GD's, see
"Consistency rules" in `gd-validation`. RLQ ids are bare XrefIds. Shipped: `configs/rlq-{v01,v02}-consistency-rules.json`.

## The multi-row parser

`RlqV01QuestionParser.Parse` / `RlqV02QuestionParser.Parse` (static; signature `(rows, layout, config,
messages)`) are **bespoke multi-row** parsers:

- **Grouping key = XrefId** (col Q for v01, col R for v02), repeated identically on every row of a question.
  A maximal run of contiguous rows with the same non-blank XrefId is one question, unless a row has a question number or
  text of its own: it then starts a new question, and the identity gate reports the duplicated id (user decision
  2026-12-28; before, two neighbouring questions with one id were read as one). A continuation row has neither. The
  identity check and the RLQ injects share the parsers.
- **Once-per-question fields are merged cells** — their value sits on the group's FIRST (top) row and reads
  blank on continuation rows, so they are read from the first row.
- **The explanation triplet (I / J / K)** is per-row and accumulated across the group in row order.
- **Sections only.** Section-header rows come from the `QuestionnaireLayout` (built by
  `LayoutParser.Parse` with empty `chapterRows`); the section name is read from each header's name column
  (column D for RLQ). Rows outside any section's question-row extent are skipped, consistent with
  `QuestionParser`.

The v02 parser delegates `RlqExplanationRow` from the v01 namespace (shared, not cloned).

## DV patching + range-ref resolution

Both profiles declare **two `DvRoles`: answer → H and material-change → L**. After parsing, the task patches
each role's four DV fields via `DvPatcher.Patch` (address-driven `IExcelStructureReader.ReadCells`, so
blank-but-DV'd cells are captured). The profile's `ApplyDv` resolves **inline** List DVs into
`…DvListValues`; a post-patch **`DvRangeRefResolver.Resolve`** pass then resolves **range-ref / named-range**
List DVs for both H and L, for the current response and the template only (without it, a non-inline L DV stays null and Rule 2's `dv-list-unresolvable`
Fatal would fire spuriously). This is what lets the DV-conformance and Rule-2 checks see the resolved
controlled vocabulary.

## Section header stop

Before parsing, every declared section row of the three workbooks is compared with its `expectedName`, each workbook with
its own structure file (`SectionHeaderGate`; an empty row counts, extra spaces don't). A mismatch gives Fatal
`structure.section-header-mismatch` per header and `Halted=true`; nothing else runs, the allowed-empty and consistency files
aren't checked against the template (user decision 2026-12-28; not checked before). An override changes the severity only.

## Findings (v01: 16 / v02: 19)

Authority for the counts and the exact-set: `RlqV02ProfileCatalogueTests` (v01 = 16 ids, v02 = 16 + 3 = 19;
v02 ⊇ v01; exactly three new ids). Each finding is identified by a finding-id string; default severities are
config-overridable via `SeverityOverrides`.

**Baseline / shared (the 16 v01 ids — all carried into v02 unchanged):**

| # | Finding id | Check | Default | Emitting primitive |
|---|---|---|---|---|
| 1 | `structure.xrefid-empty-or-duplicated` | Structure | **Fatal** | `MalformedKeyCheck` (identity gate) |
| 2 | `input-cell.material-change.missing` | MissingResponse | Error | `RequiredInputCellAnyValue` (material-change); message `Material change of definition: No answer provided.` (`InputCellMessages.MaterialChangeMissing`, since 2026-12-17) |
| 3 | `input-cell.answer.missing` | MissingResponse | Error | `RequiredInputCellAnyValue` (answer) |
| 4 | `structure.question-removed` | Structure | Error | `WithinYearStructureCheck` |
| 5 | `structure.question-added` | Structure | Error | `WithinYearStructureCheck` |
| 6 | `structure.question-row-shifted` | Structure | Error | `WithinYearStructureCheck` |
| 7 | `constraint.answer-dv.validation-rule-changed` | FrozenConstraint | Error | `FrozenConstraintCell` (answer-dv); message names both rules (`Expected (template): …. Actual (response): ….`, `DvRuleMessages.RuleChanged`, since 2026-12-17) |
| 8 | `constraint.material-change-dv.validation-rule-changed` | FrozenConstraint | Error | `FrozenConstraintCell` (material-change-dv); message as #7 |
| 9 | `input-cell.answer.not-conformant` | InputConformance | Error | `DvConformanceCell` (answer) |
| 10 | `input-cell.answer.dv-vocabulary-unresolvable` | InputConformance | Error | `DvConformanceCell` (answer) |
| 11 | `input-cell.material-change.not-conformant` | InputConformance | Error | `DvConformanceCell` (material-change) |
| 12 | `input-cell.material-change.dv-vocabulary-unresolvable` | InputConformance | Error | `DvConformanceCell` (material-change) |
| 13 | `cross-year.answer-deviation` | Deviation | Information | `CrossYearDeviationCell` (answer, `materialChangeSelector` = L); every question whose XrefId the previous year has, whatever its wording |
| 14 | `input-cell.explanation.incomplete` | MissingResponse | Error | `ExplanationCompletenessCell<T>` (both versions) |
| 18 | `static-cell.reference-text-altered` | FrozenValue | Warning | `QuestionTextAlteredCell` at the changed cell: `D` (since 2026-12-21), `C`, `E`, `F`, `I` (since 2026-12-28), both versions |
| 19 | `structure.section-header-mismatch` | Structure | **Fatal** | `SectionHeaderGate` (before parsing, halts) |

`cross-year.answer-deviation` (PO decision 2026-12-17: Information by default, was Warning; message from
`QuestionnaireValidation/Messages/DeviationMessages`): `The value in cell H13 (6) indicates a significant relative
change compared to the previous value (4). The question 'material change of definition' is answered with 'No'.`
A blank L gives `… is not answered.`; the percentage and threshold are not shown. Pairs whose larger absolute
value is below `deviationMinimumValue` are not checked.

**Arithmetic** (`QuestionnaireValidation/Checks/AnswerDeviation`, shared with GD since 2026-12-30): each side is the cell's own
number, else its text. In a text a single comma that can't separate thousands is a decimal comma (`2,5` = 2.5, `0,125` =
0.125); `1,234` and `1,713,402.75` are thousands. A change of exactly the threshold counts (a rounding error of the double
doesn't decide), and an unchanged answer never does, also with threshold 0.

`static-cell.reference-text-altered` (user decision 2026-12-21; until then an edited question text was not reported):
the response's question text differs from the empty template's (exact, so a trailing space counts). CLQ's id, severity
and sentence, plus both texts with whitespace as glyphs (`WhitespaceGlyphs`): `Frozen reference text differs from the
template in: question text.` / `Expected (template): …` / `Actual (response): …`; an emptied cell reads `(empty)` and the
finding names the question by the template's text.

**All auditor texts** (user decision 2026-12-28; until then only the question text): question number (C), guidance (E),
requested format (F) and requested explanation (I) are compared the same way, row by row, one finding per changed cell
(`… differs from the template in: guidance.`). The parsers keep each row's raw cells (`AuditorCells` on
`RlqExplanationRow` / `GdExplanationRow`), so an emptied cell counts although a merged value is carried down. RLQ pairs the
rows of a question by position, GD by the full XrefId (`AuditorRowView.Key`). A text in a row only one workbook has is
reported too: `(row missing; template row 10)` at the template's row, or `(no such row)`. So two questions with swapped ids
give one finding per differing text, besides the row-shift finding. Known limit of the pairing by position: when a middle
row of a question is missing, its texts are compared with the next row's, and the last row is reported as missing.

**New in v02 (the three exact-set additions):**

| # | Finding id | Check | Default | Emitting primitive |
|---|---|---|---|---|
| 15 | `input-cell.material-change-explanation.conditionally-required-missing` | ConditionalRequirement | Error | `ConditionalRequirement` (Rule 1) |
| 16 | `config.material-change-explanation.trigger-not-in-dv-list` | ConfigConsistency | **Fatal** | `ConfiguredTriggerInDvList` (Rule 2a) |
| 17 | `config.material-change-explanation.dv-list-unresolvable` | ConfigConsistency | **Fatal** | `ConfiguredTriggerInDvList` (Rule 2b) |

> **Don't confuse `dv-vocabulary-unresolvable` with the new v02 surface.** `input-cell.{role}.dv-vocabulary-unresolvable`
> (#10 / #12) is an **existing baseline** id — emitted by `DvConformanceCell` (InputConformance, default
> **Error**), present in BOTH v01 and v02. The genuinely-new v02 ids are #15–#17, and #16/#17 are
> `config.*` / **ConfigConsistency** / **Fatal** (from `ConfiguredTriggerInDvList`), not `input-cell.*`.

`ExplanationCompletenessCell<T>` (core, `QuestionnaireValidation/Checks/`) is one generic check, wired in
`RlqV01Profile` and `RlqV02Profile` (and in the GD profiles). Each profile passes a selector that projects its
question's per-row I/J/K triplets into `ExplanationRowView`s. It emits #14 `input-cell.explanation.incomplete`
at `K{row}` for every row where the TEMPLATE's row requests an explanation (col I) but the current explanation (col K) is
blank (user decision 2026-12-28: before, the response's own I decided, so clearing it hid the gap); a row the template
doesn't have (added question, answer or row) is judged by its own I. It
and skips `WithinYearJoin.NotEvaluatedMalformedKey` rows.

## The two v02 checks — Rule 1 / Rule 2

Both are wired only in `RlqV02Profile` (v01 has neither):

- **Rule 1 — `ConditionalRequirement<RlqV02Question>`.** Column **M** (HowExplanation) is required when
  column **L** (MaterialChange) holds a value in `config.MaterialChangeExplanationTriggers` (`["Yes"]`).
  Selectors: target `q.HowExplanation`, trigger `q.MaterialChange`, provided-by `q.ProvidedBy`. Emits #15
  (`…conditionally-required-missing`, Error) when the trigger holds but M is blank.
- **Rule 2 — `ConfiguredTriggerInDvList<RlqV02Question>`.** On column **L**, verifies that each configured
  trigger value is a member of L's template DV vocabulary (`q.MaterialChangeDvListValues`, populated by the
  range-ref resolver pass). Emits #16 (`trigger-not-in-dv-list`) when a trigger is absent from the list, and
  #17 (`dv-list-unresolvable`) when L's vocabulary could not be resolved at all — both ConfigConsistency,
  **Fatal**.

Note column **M has no data-validation** — no DV-role is declared for it; only H and L carry DV-roles.

## Workflow topology

The two committed validation-trial workflows are 5-node and mirror the CLQ topology:

```
load-current-response  (StaticFileSource → rlq_current_response.xlsx)   ──┐
load-empty-template    (StaticFileSource → rlq_empty_template.xlsx)      ──┤→ validate (RiskLevelQuestionValidation_v0x) → assemble (FeedbackChecklistAssembler)
load-previous-response (StaticFileSource → rlq_previous_response.xlsx)  ──┘
```

`validate` writes `rlq-v0x-validation-report.json`; both structure-file parameters name
`configs/rlq-v0x-validation-trial-structure.json` (the production file with the two fixture sections, staged by the
end-to-end tests — not committed), `deviationThreshold "0.25"`, v02 `materialChangeExplanationTriggers "Yes"`; `assemble`
receives `validate.report` on input key `findings01` and produces an **`.xlsx`** feedback checklist via the
shared, version-agnostic `configs/feedback-checklist-assembler-config.json`. Committed workflow files:
`workflows/rlq-v01-validation-trial.json`, `workflows/rlq-v02-validation-trial.json`.

## Trial / worked example

Integration trials live under `tests/ItrqTool.Integration.Tests/RlqV01/` and `…/RlqV02/`:

- **`RlqV01BaselineFactory` / `RlqV02BaselineFactory`** build a fully-consistent **zero-findings** trio;
  `SyntheticStructureJson` (= `RlqStructureTestJson.WithSyntheticSections`: the production structure file with the
  fixture sections 5:6-10 and 12:13-13) and `TaskParameters(structurePath, previousStructurePath?)` wire the task; **`RlqV01WorkbookWriter`** emits the multi-row workbooks (with the answer/material-change
  DVs) for perturbation.
- **v01** proves each finding family as an exact set via per-family `RlqV01*PerturbationTests` (input-presence,
  XrefId-integrity, structure, frozen-constraint, DV-conformance + range-ref/named-range,
  DV-vocabulary-unresolvable, cross-year-deviation, explanation-completeness), plus `RlqV01ReaderParserTests`.
- **v02** adds `RlqV02ConditionalRequirementPerturbationTests` (Rule 1),
  `RlqV02ConfiguredTriggerInDvListPerturbationTests` (Rule 2),
  `RlqV02DvVocabularyUnresolvablePerturbationTests`, and **`RlqV02InheritedFindingSetReproofTests`** (the 14
  baseline ids carried into v02). `RlqV02ProfileCatalogueTests` (in `ItrqTool.Tasks.Tests`) pins the 14/17
  catalogue counts and the three new descriptors' check+severity.
- **`RlqV01EndToEndWorkflowTests` / `RlqV02EndToEndWorkflowTests`** run the trial workflows through the full
  engine (all five tasks) and assert the workflow succeeds and the checklist XLSX is produced.
- **Previous structure:** `RlqV01PreviousStructurePerturbationTests` (previous with "Section Two" one row lower and
  a changed xrefId header: own file → exactly the H13 deviation; current file for both → one Fatal gate finding).
- **Task unit tests:** `tests/ItrqTool.Tasks.Tests/RiskLevelQuestionValidationV01/RiskLevelQuestionValidationTaskTests`
  (both tasks, mocked reader): parameters, files, structure-file version/role/ED rejections, settings, overrides,
  gate per file, previous with its own geometry, malformed previous key at the previous xref column, cancellation;
  allowed-empty list (blank H/L of a listed question, missing file, wrong questionnaire/version, key not in the
  template, template check skipped on a malformed template key).
- **Allowed-empty exact-set (integration):** `RlqV01/RlqAllowedEmptyAnswersPerturbationTests` — both tasks, x3
  listed: blank H8/L8/K8–K10 + H6 → only H6 (without the list: all six); filled H8 with K8 blank → K8; blank L8 →
  nothing; v02 L8 "Yes" with M8 blank → the M8 ConditionalRequirement finding; `x9` / `x3:A-01` → task fails.

## RLQ inject (v01 → v02) — pointer

The RLQ stack also ships two cross-version injectors, both documented in the **`inject-tasks`** skill:
`RiskLevelQuestionInject_v01_to_v02` (`RiskLevelQuestionInjectV01ToV02Task`) and the entity-ED clone
`RiskLevelQuestionInjectED_v01_to_v02` (three answer arms: total, Holding, EBOe). Both are
**reference-injection only — no carry-forward**, both reuse the RLQ v01/v02 parsers and configs, and on
an `Agree` match the standard one writes previous answer **H → G** (typed, gated by
`InjectionValueGuard` against the DV rule of the v02 **current-answer column H** — not G's own DV), explanations **K → J**, provided-by **O → P**;
column M is never injected.

**VCP-frozen.** Per "Version contract permanence" in CLAUDE.md, each inject pair's read/write outputs
are a permanent contract — implementation may be refactored, but the pair's observable behaviour must not
change.

## Relationship to CLQ + the core pattern

Like CLQ, RLQ runs on the version-neutral `QuestionnaireValidation` core — a per-version record
(`: IAlignmentIdentity`), a config, a `…Profile.Build` composing extension primitives, and a thin task. It
differs in: **multi-row questions** (bespoke `RlqV0xQuestionParser`, not the shared `QuestionParser`); the
task calls **`RunFromParsedGated`** (not `Run` / `RunFromParsed`) with the identity-integrity gate;
**sections only, no chapters**; and findings come entirely from extension primitives (no `ClqBaselineChecks`
baseline). Adding a within-year input column is the cheap path — see the **auditor-change-runbook** skill
(which also covers this multi-row, bespoke-parser-via-`RunFromParsedGated` path). A **cross-year-relevant**
change (new identity key, different matching basis) is out of scope → duplicate-and-defer to a new stack.
