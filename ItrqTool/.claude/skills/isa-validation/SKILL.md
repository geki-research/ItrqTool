---
name: isa-validation
description: ISA validation task — InformationSharingAgreementsValidation_v01 (InformationSharingAgreementsValidationV01Task) for the "Information sharing agreements" sheet. A plain table — title B2, headers row 3, agreement rows 4–535 (B name, C date of validation of membership Date DV, D date of cessation Date DV, E scope); the template's Date DV runs on to row 1000 but the table ends at 535. The structure file configs/isa-v01.json (IsaStructure / IsaStructureLoader — sheet, title, table rows + columns; one file per reference year), the parameters (currentStructureFullFilename, previousStructureFullFilename, severityOverrides, requestedDataNotApplicable), IsaReader (one blank-safe ReadCells per workbook + ReadRows below the table), IsaAligner (row key, current ↔ template), IsaScoped, the checks (IsaRequiredCell, IsaDuplicateNameCheck, IsaDateOrderCheck, IsaRowGapCheck, IsaRowOutsideTableCheck) and the cross-year rule IsaAgreementNotListedCheck (cross-year.agreement-not-listed — last year's agreement without a cessation date must be listed again; names trimmed, case-insensitive), the 14-id catalogue, the trial workflow and the IsaV01 integration fixtures. Load when working on ISA validation, its structure file, reader, checks or trial.
---

# ISA — Information sharing agreements validation (v01)

`InformationSharingAgreementsValidation_v01` (`Tasks/InformationSharingAgreementsValidationV01Task`, code in
`InformationSharingAgreementsValidation/`) validates the current-year "Information sharing agreements" sheet
against the empty auditor template and the previous-year response, emitting a `ValidationReport` for the
`FeedbackChecklistAssembler`. Third small-sheet validator after RLE and GCL; built in GCL's shape and
self-contained (duplicate-and-defer, user decision 2026-12-18: extract the shared simple-table code — cell /
placeholder, scoped wrapper, row gap, rows below, duplicate key, required cell — when Entities in scope, the
third table sheet, arrives). Decisions below are the user's, 2026-12-18.

Inputs `currentResponse` / `emptyTemplate` / `previousResponse`; output `report`. `Succeeded:false` only for
missing/invalid parameters, missing inputs/files, an invalid structure file, a schema asset error or an
unexpected exception (e.g. a missing sheet). Findings — including Fatal — are data. Nothing halts.

## Sheet model (v01 layout)

- B2:E2 title (merged): "Information-sharing arrangements in line with Article 45 of Regulation (EU) 2022/2554".
- Headers on row 3: B "Name", C "Date of validation of membership", D "Date of cessation of membership",
  E "Scope of information exchange". G:M hidden and empty.
- Table rows **4–535** (where the bordered formatting ends — user decision). The template's Date DV
  (`GreaterThan 1`) covers **C4:D1000**; rows 536–1000 are outside the table all the same.
- No placeholders, no label fields, no totals, no number column. The placeholder rule (GCL's: trimmed text
  starting with `<` or ending with `>` counts as missing) is kept for consistency.

## Structure file

`configs/isa-v01.json` (`IsaStructure`, loaded strictly by `IsaStructureLoader.Load(json, "v01")`):

```json
{ "questionnaire": "isa", "version": "v01", "formatVersion": 1, "sheetName": "Information sharing agreements",
  "title": { "column": "B", "row": 2, "text": "Information-sharing arrangements in line with Article 45 …" },
  "table": { "headerRow": 3, "firstRow": 4, "lastRow": 535,
             "columns": { "name": { "column": "B", "header": "Name" }, "validationDate": {…}, "cessationDate": {…}, "scope": {…} } } }
```

- All parts required; unknown properties/roles rejected. title.row above headerRow; firstRow > headerRow;
  lastRow ≥ firstRow; table letters distinct; headers non-null (`""` for blank).
- `ToWorksheetSchema()`: the title cell (own row) + the four headers on headerRow → structure gate via
  `InMemoryWorksheetStructureMediator` (no `schemas/` file). No label gate: the sheet has no label cells.
- Per reference year by convention. The previous response is read with `previousStructureFullFilename`
  (its table may sit elsewhere); naming one file twice is fine when nothing changed.

Node parameters: `currentStructureFullFilename` (current + template), `previousStructureFullFilename`
(previous), optional `severityOverrides` (`id=Severity;…`, ids checked against the catalogue **before** any
workbook is read), optional `requestedDataNotApplicable` (default `N/A`; no requested-type column, so every
finding carries it).

## Pipeline (task body)

1. Parameters → files exist → both structure files → profile → override ids checked.
2. Structure gate (title + headers): current + template against the current file, previous against the
   previous file (two mediators, both `isa`/`v01`). Mismatch → Fatal `structure.unexpected-worksheet-structure`
   prepended (not in the catalogue; one per workbook, naming the differing header cells), the run continues;
   AssetError → `Succeeded:false`.
3. `IsaReader.Read` per workbook with its own file: ONE `ReadCells` for the four columns as ranges
   (`B4:B535`, …); dropdown lists resolved for the two date columns only, not for the previous response. Current only: `ReadRows` lists populated rows below lastRow. One `IsaRow` per table row,
   key `row-{n}`, `IsUsed` = any of B–E has text (a placeholder counts as content).
4. `IsaAligner.Align`: current ↔ template by key (`JoinedByXrefId`), CrossYear always `Neither`.
5. `ValidationPipeline.RunFromAlignedGated` with `IsaV01Profile`, then `IsaRowOutsideTableCheck.Emit` and
   `IsaAgreementNotListedCheck.Emit` appended (in that order).

`IsaScoped` wraps each check: every table row (gap, DV unchanged) or the used rows only (input), with
QuestionText set to the column's header. QuestionNumber is always null.

## Findings (catalogue: 14 ids, all RequestedData = the N/A parameter)

| id | Default | Check | Cell |
|---|---|---|---|
| `structure.agreement-row-gap` | Warning | Structure | B{n} of a used row after empty table row(s), incl. empty rows at the top |
| `constraint.{validation-date,cessation-date}.validation-rule-changed` | Error | FrozenConstraint | C{n}, D{n} (every table row) |
| `input-cell.name.missing` / `.duplicate` | Error | Missing / SanityCheck | B{n} of a used row; duplicate = trimmed, case-insensitive (`IsaNames`), at every later row |
| `input-cell.validation-date.missing` / `.not-conformant` / `.dv-vocabulary-unresolvable` | Error | Missing / InputConformance | C{n} of a used row (vs template DV) |
| `input-cell.cessation-date.not-conformant` / `.dv-vocabulary-unresolvable` | Error | InputConformance | D{n} when filled (optional: an ongoing membership has none) |
| `sanity.cessation-date.before-validation-date` | Error | SanityCheck | D{n}; both cells native dates (DateTime or a date serial), else skipped; only the day counts, not a time of day |
| `input-cell.scope.missing` | Error | MissingResponse | E{n} of a used row |
| `structure.row-outside-table` | Warning | Structure | the populated cells of a row below lastRow (current only) |
| `cross-year.agreement-not-listed` | **Warning** | MissingResponse | this year's name range (`B4:B535`) — see below |

**Cross-year rule** (`IsaAgreementNotListedCheck`): a used row of the PREVIOUS response with a name and no
cessation date (no date in the cell: blank, a placeholder, or a text such as `ongoing`) was active at the end of last year, so it must be listed again this
year, with or without a cessation date. No current used row with the same name (trimmed, case-insensitive)
→ one finding per distinct name, naming last year's cell. Previous rows with a cessation date or without a
name are not checked. Only a date counts as a cessation date (user decision 2026-12-28; before, any text did): a date
cell, or a text in one of the fixed formats of `IsaDateOrderCheck.HoldsDate` (`31.12.2025`, `2025-12-31`, `31/12/2025`,
`31 December 2025`, German month names, each also with a time). A row whose cessation cell repeats the column header is not an agreement.

Messages: `Missing data.` / `Missing data: the placeholder '…' was not replaced.`; not-conformant and
rule-changed via `DvRuleMessages`; `The date of cessation at D5 (2020-01-01) is earlier than the date of
validation at C5 (2021-06-15).`; `Agreement name 'x' at B6 is already used at B5.`; `Agreement row 9 follows
empty table rows 6–8.`; `Agreement 'X' is listed in last year's response (B6) without a date of cessation, but
is not listed in this year's table (B4:B535).`

Not checked (user decision): the scope text's content, cross-year date changes, the DV past row 535.

**Text in a date cell — an edge case, left as is (user decision 2026-12-18):** for a cell that holds TEXT, the
shared Date DV conformance check (`DvConformanceEvaluator`, every validator) reads the text as a number, else as an
invariant (US/English) date. So text such as `March 2019`, `12/31/2025` or `2024` conforms, while `early 2019` or
`31.12.2025` does not. This is largely academic: every date the validators expect carries a template Date DV (2025
template: GD, RLQ, RLE, RLCS, GCL, ISA), and with the DV in place Excel rejects typed non-dates and stores a typed
`March 2019` as a real date. A typed `2024` becomes the number 2024, which Excel's own rule also accepts. Text gets
in only through paste-values (which bypasses the DV but keeps it) or a file written by another tool; a normal
paste replaces the DV and is reported as `validation-rule-changed`. The date-order check uses native dates only
and skips a text cell. Do not change the shared check for this without a decision: it would change shipped
versions' findings (VCP).

## Tests and trials

- Unit (`tests/ItrqTool.Tasks.Tests/InformationSharingAgreementsValidation/`): loader rejections, production
  asset (`configs/isa-v01.json`: rows 3/4/535, headers), reader (one ReadCells call, used rows, placeholders,
  rows below, range-ref list), `IsaChecksTests` (exact catalogue + exact sets through the profile over
  in-memory rows, plus the not-listed rule: trim/case, ceased, placeholder cessation, nameless row, duplicate
  previous name, previous with its own columns, override), task tests (parameters, inputs, files, overrides,
  gate per file, previous with its own structure, finding order, cancellation). `IsaTestData` builds a
  four-row table (4–7).
- Integration (`tests/ItrqTool.Integration.Tests/IsaV01/`): `IsaV01Fixture` writes v01-layout workbooks from
  the PRODUCTION structure file (clean trio: FS-ISAC, CERT-EU ceased 2025, ENISA this year; FS-ISAC, CERT-EU,
  Europol EC3 ceased 2024 last year). `IsaV01PerturbationTests` (exact sets): blank B/C/E, text date, changed
  DV on an unused row, cessation before validation, duplicate, gap, row 536, an active agreement missing,
  case/space-different name, empty table, changed header (gate, continues), previous with a shifted
  structure file + its control (shifted workbook against the production file → one gate Fatal), override, and the
  auditor template `templates/ITRQ_RefYear2025_CustomFormat_Template.xlsx` (gitignored, kept locally) as all three inputs (clean).
- End-to-end: `IsaV01EndToEndWorkflowTests` runs `workflows/isa-v01-validation-trial.json`, staging the
  workbooks and `configs/isa-v01-validation-trial-structure.json` (a copy of the production file) under the
  test `bin` — not committed.
