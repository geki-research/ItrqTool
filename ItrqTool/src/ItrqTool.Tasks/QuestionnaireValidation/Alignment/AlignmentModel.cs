namespace ItrqTool.Tasks.QuestionnaireValidation.Alignment;

// ── Generic alignment output model ───────────────────────────────────────────
//
// Version-neutral port of CLQ_v01's ClqAlignmentModel. Produced by
// AlignmentEngine.Align<T>. Consumed by version-specific check layers, which turn
// these structures into findings. This layer emits NO severities — the default
// outcome -> severity map lives in the consumer's (overridable) config:
//   Agree                  -> clean, or Warning if |answer delta| >= 2
//   XrefIdConflict         -> Error
//   NewXrefIdWithLookalike -> Warning   (attention: rescope vs fat-finger)
//   SameXrefIdTextDiverged -> Warning   (attention: heavy rewrite vs reused key)
//   Neither                -> Information
// For the two attention-raising outcomes (NewXrefIdWithLookalike,
// SameXrefIdTextDiverged) Option B holds: the previous is NEVER auto-used as a
// deviation / F-integrity baseline (PreviousMatch stays null) — the finding
// asks the human to verify.

public enum ValidationWorkbook { CurrentResponse, EmptyTemplate, PreviousResponse }

public enum MalformedKeyReason { Blank, Duplicate, Unparseable }

public enum WithinYearJoin
{
    JoinedByXrefId,            // a valid-key template question shares this XrefId
    AddedInResponse,           // current's (valid) XrefId is absent from the template
    NotEvaluatedMalformedKey   // current's OWN XrefId is blank or duplicated within currentResponse
}

public enum CrossYearOutcome
{
    Agree,                     // case 1: key + text agree on the SAME previous question → confident; previous IS the baseline.
                               //   Also: same key, and the response's text is identical to the empty template's — then the
                               //   auditor reworded the question and the key carries the identity (all response validators)
    XrefIdConflict,            // case 2: matcher confidently matches prevA but current.XrefId points to prevB (A!=B) →
                               //   the key and the text disagree about identity. (consumer default: Error)
    NewXrefIdWithLookalike,    // case 3: current has a NEW XrefId (absent from previous) BUT a confident textual twin
                               //   exists in previous → legit rescope OR fat-fingered/mistyped key. RAISE ATTENTION.
                               //   (consumer default: Warning)
    SameXrefIdTextDiverged,    // case 4: current shares an XrefId with a previous question (key asserts SAME identity)
                               //   BUT the text diverged below the match threshold → legit heavy rewrite OR reused key
                               //   that should have been retired. RAISE ATTENTION. (consumer default: Warning)
                               //   Validation: only when the response's text also differs from the empty template's (or the
                               //   question is not in the template); otherwise Agree
    Neither,                   // case 5: NO XrefId counterpart AND no textual match → ordinary new/orphan. (default: Information)
    NotEvaluatedMalformedKey   // current's OWN XrefId is malformed → cross-year not evaluated
}

public sealed record MalformedKey(
    ValidationWorkbook Workbook,
    int RowNumber,
    string? XrefId,            // the offending value: null/empty for Blank; the duplicated value for Duplicate
    MalformedKeyReason Reason);

public sealed record AlignedQuestion<T>(
    T Current,
    // within-year (currentResponse vs emptyTemplate)
    WithinYearJoin WithinYear,
    T? TemplateMatch,                     // non-null IFF WithinYear == JoinedByXrefId
    bool RowShifted,                      // meaningful only when JoinedByXrefId: template row != current row
    bool TextMismatched,                  // meaningful only when JoinedByXrefId: raw OriginalText differs (exact)
    // cross-year (currentResponse vs previousResponse) — Option B
    CrossYearOutcome CrossYear,
    T? PreviousMatch,                     // CONFIDENT baseline (deviation/F-integrity); non-null IFF CrossYear == Agree
    T? XrefIdCounterpart,                 // valid-key previous question sharing current's valid XrefId; non-null when
                                          //   one exists (Agree / XrefIdConflict / SameXrefIdTextDiverged). For messaging
                                          //   only — NEVER auto-used as a baseline (it surfaces as PreviousMatch only on Agree).
    T? MatcherCandidate,                  // matcher's textual Hungarian pick (informational; may equal PreviousMatch on Agree); null if none
    double? MatcherBaseScore);            // BASE similarity of MatcherCandidate (NOT adjusted); null if no candidate

public sealed record AlignmentResult<T>(
    IReadOnlyList<AlignedQuestion<T>> Aligned,    // one per currentResponse question, input order preserved
    IReadOnlyList<T> WithinYearRemoved,           // valid-key template questions with no currentResponse counterpart
    IReadOnlyList<MalformedKey> MalformedKeys);   // across all three workbooks
