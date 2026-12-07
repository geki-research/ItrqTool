
namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02PerAnswerEmit — GD v02 fork of GdPerAnswerEmit (type-only) ──
//
// Logic copied verbatim from the v01 class and retyped to GdV02Question / GdV02Answer (a sibling
// record of GdAnswer, not a subtype, so the v01 class cannot accept it). Behaviour, finding ids,
// messages and gates are identical to GdPerAnswerEmit; see that file for the full design notes.

public static class GdV02PerAnswerEmit
{
    /// <summary>
    /// The per-answer cell address: the column letter joined to the answer's own anchor row,
    /// where the merged once-per-answer cells (G/H/L/M/P) sit. Per-row explanation cells (I/J/K)
    /// address off their <c>GdExplanationRow.RowNumber</c> instead and do not use this helper.
    /// </summary>
    public static string CellAddress(string column, GdV02Answer answer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        ArgumentNullException.ThrowIfNull(answer);
        return $"{column}{answer.AnchorRow}";
    }

    /// <summary>
    /// The no-op section gate: every question is in scope. The default for checks that have no
    /// section restriction (e.g. the per-answer frozen-constraint / conformance / deviation
    /// checks, which gate at qid + answer grain only).
    /// </summary>
    public static readonly Func<GdV02Question, bool> AllSections = static _ => true;

    /// <summary>
    /// Builds a section gate that admits a question iff its <see cref="GdV02Question.SectionName"/>
    /// is in <paramref name="applicableSections"/>. Used by the material-change (L) required-input
    /// check with the sections whose config entry has MaterialChangeRequired (BL-037).
    /// </summary>
    public static Func<GdV02Question, bool> SectionsIn(IReadOnlySet<string> applicableSections)
    {
        ArgumentNullException.ThrowIfNull(applicableSections);
        return q => applicableSections.Contains(q.SectionName);
    }
}
