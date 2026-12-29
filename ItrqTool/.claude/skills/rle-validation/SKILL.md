---
name: rle-validation
description: RLE validation task — RiskLevelExposureValidation_v01 (RiskLevelExposureValidationV01Task) for the "IT Risk Level Assessment" sheet. Two-row domains (domain name in D on row n; previous answer E, previous explanation F, current answer G, current explanation H, provided-by K on row n+1), the structure file configs/rle-v01.json (RleStructure / RleStructureLoader — sheet, header row, role → column letter + row-2 header, domains; one file per reference year), the parameters (currentStructureFullFilename, previousStructureFullFilename, severityOverrides via the shared SeverityOverridesParameter), RleReader (one blank-safe ReadCells per workbook, DV from the cells, range-ref lists via DvRangeRefResolver), the domain-name gate (structure.domain-header-mismatch, halts), RleAligner (by domain name; previous year only where it has the domain), RleV01Profile (core RequiredInputCellAnyValue / DvConformanceCell / FrozenConstraintCell + RleAnswerChangedCell — cross-year.answer-changed, Information; RleDomainPrefixedCheck — messages open with the risk domain), the in-memory structure gate, the trial workflow and the RleV01 integration fixtures. Load when working on RLE validation, its structure file, reader, aligner, checks or trial.
---

# RLE — IT Risk Level Assessment validation (v01)

`RiskLevelExposureValidation_v01` (`Tasks/RiskLevelExposureValidationV01Task`, code in
`RiskLevelExposureValidation/`) validates the current-year "IT Risk Level Assessment" sheet against the
empty auditor template and the previous-year response, emitting a `ValidationReport` for the
`FeedbackChecklistAssembler`. It decided BLG-0065 for RLE: a special-purpose, versioned stack on the
QuestionnaireValidation core, configured like GD (structure file + node parameters). More small-sheet
validators follow: Gross costs and losses (`gcl-validation`) and Information sharing agreements
(`isa-validation`) are built, both self-contained (user decisions 2026-12-18); Entities in scope is still to
come. Extract the shared shape (structure DTO, cell reader, aligner) when a later sheet shows what
is common — RLE is duplicate-and-defer.

Inputs `currentResponse` / `emptyTemplate` / `previousResponse`; output `report`. `Succeeded:false` only for
missing/invalid parameters, missing inputs/files, an invalid structure file, a schema asset error or an
unexpected exception (e.g. a missing sheet). Findings — including Fatal and halts — are data.

## Sheet model

Header row 2. Each **domain** is two rows: row n holds its name in **D**; row n+1 holds **E** previous answer,
**F** previous explanation, **G** current answer (template DV List `"1,2,3,4"`), **H** current explanation,
**K** provided by. I (due date) and J (status) are not read. The production structure file (`configs/rle-v01.json`) lists four domains: IT security
risk (D3, answers row 4), IT availability and continuity risk (D5/6), IT change risk (D7/8), IT data integrity
risk (D9/10). A new or moved domain is a structure-file edit, not code.

## Structure file

`configs/rle-v01.json` (`RleStructure`, loaded strictly by `RleStructureLoader.Load(json, "v01")`):

```json
{ "questionnaire": "rle", "version": "v01", "formatVersion": 1,
  "sheetName": "IT Risk Level Assessment", "headerRow": 2,
  "columns": { "domain": { "column": "D", "header": "Questions to the IT Risk Level\n…" }, "answer": { "column": "G", "header": "↓ Overall IT Risk Level Self-Assessment ↓" }, … },
  "domains": [ { "row": 3, "name": "IT security risk" }, … ] }
```

- Roles (all required): domain, previousAnswer, previousExplanation, answer, explanation, providedBy; each
  `column` + `header` (row-2 text, verbatim from the template; `""` for blank) + optional `acceptedVariants`.
  Distinct valid letters. Unknown roles/properties are rejected.
- Domains: ≥ 1; names non-blank, untrimmed-free, unique; `row` > headerRow; no domain may use another's
  name or answer row.
- D2 names the reference period, so the file is **per reference year**. The previous response is read with
  `previousStructureFullFilename` (headers and domains may differ); naming one file twice is fine when nothing
  changed. `ToWorksheetSchema()` feeds the structure gate through `InMemoryWorksheetStructureMediator`
  (no `schemas/` file).

Node parameters: `currentStructureFullFilename` (current + template), `previousStructureFullFilename`
(previous), optional `severityOverrides` (`id=Severity;…`, `QuestionnaireValidation/Config/SeverityOverridesParameter`,
shared with GD). Override ids are checked against the catalogue **before** any workbook is read.
Optional `requestedDataNotApplicable` (default `N/A`): RLE has no requested-type column, so every finding
(incl. the domain-name gate and worksheet structure) carries this text as `RequestedData`. See the
`RequestedData` convention in `clq-validation-v02`.

## Pipeline (task body)

1. Parameters → files exist → load both structure files (`v01`) → profile → override ids checked.
2. Structure gate: current + template against the current file, previous against the previous file (two
   mediators — both files are `rle`/`v01`). Mismatch → Fatal `structure.unexpected-worksheet-structure`
   prepended (not in the catalogue); AssetError → `Succeeded:false`.
3. `RleReader.Read` per workbook with its own file: ONE `ReadCells` for D{n} and E/F/G/H/K{n+1} of every
   domain (DV comes with the cells; inline lists parsed, range-ref/named lists via `DvRangeRefResolver`,
   not for the previous response).
   `RleQuestion.RowNumber` = answer row; `XrefId` = question text = the configured domain name.
4. **Domain-name gate** (`RleDomainHeaderGate`): D{n} (trimmed, Ordinal) ≠ configured name — **an empty cell
   counts** — in any workbook → Fatal `structure.domain-header-mismatch` at `D{n}`, report `Halted=true`,
   nothing else runs.
5. `RleAligner.Align`: template join by name (`JoinedByXrefId`); previous by name → `Agree`, else `Neither`
   (no cross-year check — validation is about the current response). No malformed keys.
6. `ValidationPipeline.RunFromAlignedGated` with `RleV01Profile`.

## Findings (catalogue: 7 ids)

| id | Default | Check | Cell |
|---|---|---|---|
| `structure.domain-header-mismatch` (gate, halts) | Fatal | Structure | `D{n}` |
| `input-cell.answer.missing` | Error | MissingResponse | `G` |
| `input-cell.answer.not-conformant` / `.dv-vocabulary-unresolvable` | Error | InputConformance | `G` (vs template DV) |
| `constraint.answer.validation-rule-changed` | Error | FrozenConstraint | `G` (current DV ≠ template DV) |
| `input-cell.explanation.missing` | Error | MissingResponse | `H` (always required) |
| `cross-year.answer-changed` | **Information** | Deviation | `G` — differs (trimmed text) from last year's G for the same domain; blank either side skipped (`RleAnswerChangedCell`) |

Messages (RLE opts in on the core checks; CLQ/RLQ keep the default texts, except `validation-rule-changed`):
- every per-domain message opens with the risk domain, e.g. `IT security risk: Answer at G4 changed from 1 (previous
  year) to 2.` (`RleDomainPrefixedCheck` wraps every check in `RleV01Profile`; user decision 2026-12-21). The texts
  below follow that prefix; the two `structure.*` findings have none;
- `…missing`: `Missing data (risk level).` / `Missing data (explanation).` (`RleV01Profile.MissingAnswer` /
  `MissingExplanation` → `RequiredInputCellAnyValue` `missingMessage`);
- `not-conformant` (`DvConformanceCell` `describeRules: true`): names the TEMPLATE's rule the value was checked
  against, e.g. `… is not allowed by the data-validation rule: List: 1 | 2 | 3 | 4.`; when the response's rule
  differs, `Expected (template): … Actual (response): …`;
- `validation-rule-changed` (`FrozenConstraintCell`; every validator since 2026-12-17): expected and actual rule;
- `structure.domain-header-mismatch`: one sentence, then `Expected:` / `Actual:` lines with whitespace as glyphs
  (`Shared/WhitespaceGlyphs`; names are compared exactly after trimming, so a no-break space must show).
Rule wording: `QuestionnaireValidation/Messages/DvRuleMessages` (shared with GD).

Not checked (user decision): E/F (carried forward), K (finding metadata only), I/J.

## Tests and trials

- Unit (`tests/ItrqTool.Tasks.Tests/RiskLevelExposureValidation/`): structure loader rejections, production
  asset (`configs/rle-v01.json`: 4 domains, letters D/E/F/G/H/K), reader, aligner + change check + gate +
  exact catalogue, task tests (parameters, files, overrides, gate per file, halt, previous with its own
  structure, cancellation); `QuestionnaireValidation/SeverityOverridesParameterTests`.
- Integration (`tests/ItrqTool.Integration.Tests/RleV01/`): `RleV01Fixture` writes workbooks laid out by a
  structure file — by default the PRODUCTION file, so the real production headers go through the real gate
  (clean trio: G = 2/3/2/1 both years). `RleV01PerturbationTests` (exact sets): blank G/H, G outside the list
  (+ change), DV changed, changed risk level, wrong domain name (halt), changed row-2 header, previous with a
  shifted structure (one row lower, three domains), and its control (same workbook against the production file →
  gate + domain-name findings, halt).
- End-to-end: `RleV01EndToEndWorkflowTests` runs `workflows/rle-v01-validation-trial.json`, staging the
  workbooks and `configs/rle-v01-validation-trial-structure.json` (a copy of the production file) under the
  test `bin` — not committed.
