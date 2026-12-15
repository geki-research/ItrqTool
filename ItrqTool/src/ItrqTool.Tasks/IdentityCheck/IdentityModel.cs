namespace ItrqTool.Tasks.IdentityCheck;

// ── The model of the identity checks: this year's empty template vs last year's ──

/// <summary>Which of the two compared templates an item comes from.</summary>
public enum IdentitySide { Current, Previous }

/// <summary>
/// One identified thing of a template: a question (CLQ, RLQ, GD) or a GD answer within its question.
/// </summary>
/// <param name="Id">The id exactly as validation and inject join on it (null when blank).</param>
/// <param name="Row">The sheet row (a GD question's or answer's anchor row).</param>
/// <param name="Number">The question number shown in the sheet, if any.</param>
/// <param name="Section">The section (CLQ: "chapter / section") the item sits in.</param>
/// <param name="Wording">The wording shown to the reader; any difference under the same id is flagged.</param>
/// <param name="MatchText">The text compared for lookalikes; equals <paramref name="Wording"/> except for GD
/// questions, whose question text is often shared by several ids (it adds the answers' requested types).</param>
/// <param name="Detail">What else tells the item apart, shown under the wording (GD questions: the answers'
/// requested types); null when there is nothing else.</param>
public sealed record IdentityItem(
    string? Id,
    int Row,
    string? Number,
    string Section,
    string Wording,
    string MatchText,
    string? Detail = null);

/// <summary>Why an id cannot take part in the comparison.</summary>
public enum UnusableReason { Blank, Duplicate, Unparseable, NoWording }

/// <summary>An id that cannot take part in the comparison.</summary>
public sealed record UnusableId(IdentitySide Side, int Row, string? Id, UnusableReason Reason);

/// <summary>The outcome for one current item.</summary>
public enum IdentityStatus
{
    /// <summary>Same id, identical compared text: the id still means the same question.</summary>
    Unchanged,
    /// <summary>Same id, but the wording differs.</summary>
    WordingChanged,
    /// <summary>Same id, but another previous question fits the new wording better.</summary>
    Conflict,
    /// <summary>A new id whose wording resembles a previous question that no longer continues.</summary>
    NewIdLookalike,
    /// <summary>A new id without a lookalike.</summary>
    NewId,
    /// <summary>The id is unusable in the previous template, so the item cannot be compared.</summary>
    NotComparable,
}

/// <summary>
/// The outcome for one current item. <see cref="SameId"/> is the previous item with the same id;
/// <see cref="Candidates"/> are the previous items the wording points to (Conflict, NewIdLookalike: all
/// tied best candidates, best first). <see cref="Closest"/> is the most similar previous item for a
/// NewId, for information.
/// </summary>
public sealed record IdentityMatch(
    IdentityItem Current,
    IdentityStatus Status,
    IdentityItem? SameId,
    double? SameIdScore,
    IReadOnlyList<IdentityItem> Candidates,
    double? CandidateScore,
    bool Swapped,
    bool OnlySpacingOrCase,
    bool IdsDifferOnlyInSpacingOrCase,
    IdentityItem? Closest,
    double? ClosestScore)
{
    /// <summary>True for the outcomes the reader must look at.</summary>
    public bool Flagged => Status is IdentityStatus.WordingChanged or IdentityStatus.Conflict or IdentityStatus.NewIdLookalike;
}

/// <summary>A previous id that no longer exists in the current template.</summary>
/// <param name="ClaimedBy">Current ids whose wording points to this item (Conflict or NewIdLookalike).</param>
public sealed record RetiredId(IdentityItem Previous, IReadOnlyList<string> ClaimedBy);

/// <summary>The result of comparing one level (questions, or one GD question's answers).</summary>
public sealed record IdentityCheckResult(
    IReadOnlyList<IdentityMatch> Matches,
    IReadOnlyList<RetiredId> Retired,
    IReadOnlyList<UnusableId> Unusable);
