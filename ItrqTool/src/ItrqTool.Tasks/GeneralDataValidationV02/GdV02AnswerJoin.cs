using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02AnswerJoin — GD v02 fork of GdAnswerJoin (and GdAnswerPair) (type-only) ──
//
// Logic copied verbatim from the v01 class and retyped to GdV02Question / GdV02Answer (a sibling
// record of GdAnswer, not a subtype, so the v01 class cannot accept it). Behaviour, finding ids,
// messages and gates are identical to GdAnswerJoin (and GdAnswerPair); see that file for the full design notes.

public readonly record struct GdV02AnswerPair(GdV02Answer Current, GdV02Answer? Counterpart);

public static class GdV02AnswerJoin
{
    /// <summary>
    /// Pairs each current answer to its TEMPLATE counterpart by AnswerId. Counterpart source is
    /// <see cref="AlignedQuestion{T}.TemplateMatch"/> (non-null only for JoinedByXrefId rows);
    /// null/absent template → every pair has a null counterpart.
    /// </summary>
    public static IReadOnlyList<GdV02AnswerPair> ToTemplate(AlignedQuestion<GdV02Question> aq)
    {
        ArgumentNullException.ThrowIfNull(aq);
        return Pair(aq.Current.Answers, aq.TemplateMatch?.Answers);
    }

    /// <summary>
    /// Pairs each current answer to its PREVIOUS counterpart by AnswerId. Counterpart source is
    /// <see cref="AlignedQuestion{T}.PreviousMatch"/> (non-null only for the cross-year Agree
    /// outcome); null/absent previous → every pair has a null counterpart.
    /// </summary>
    public static IReadOnlyList<GdV02AnswerPair> ToPrevious(AlignedQuestion<GdV02Question> aq)
    {
        ArgumentNullException.ThrowIfNull(aq);
        return Pair(aq.Current.Answers, aq.PreviousMatch?.Answers);
    }

    private static IReadOnlyList<GdV02AnswerPair> Pair(
        IReadOnlyList<GdV02Answer> current,
        IReadOnlyList<GdV02Answer>? counterpart)
    {
        if (counterpart is null || counterpart.Count == 0)
            return current.Select(a => new GdV02AnswerPair(a, null)).ToList();

        var byId = new Dictionary<string, GdV02Answer>(StringComparer.Ordinal);
        foreach (var a in counterpart)
            byId.TryAdd(a.AnswerId ?? "", a);   // unique within a question; first-wins is defensive

        return current
            .Select(a => new GdV02AnswerPair(a, byId.GetValueOrDefault(a.AnswerId ?? "")))
            .ToList();
    }
}
