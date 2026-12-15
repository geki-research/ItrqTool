namespace ItrqTool.Domain.Reporting;

/// <summary>
/// The report of an identity check task: this year's empty template compared with last year's, id first.
/// Display strings (summaries, notes, reasons) are composed by the task; the writer renders them verbatim.
/// </summary>
public record HtmlIdentityCheckReportData(
    string Title,
    string Questionnaire,
    string CurrentWorkbookPath,
    string PreviousWorkbookPath,
    string CurrentStructure,
    string PreviousStructure,
    double LookalikeThreshold,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<string> StructureProblems,   // header / chapter / section mismatches, in that order
    bool Halted,                               // true when a name mismatch stopped the comparison
    IReadOnlyList<HtmlIdentityEntry> Entries,  // one per current question or answer; flagged ones first
    IReadOnlyList<HtmlIdentityRetired> Retired,
    IReadOnlyList<HtmlIdentityUnusable> Unusable);

/// <summary>
/// A question or answer as shown in the report. <see cref="Detail"/> is what else tells it apart (GD
/// questions: the answers' requested types); null when there is nothing else.
/// </summary>
public record HtmlIdentityItem(
    string Id,
    int Row,
    string? Number,
    string Section,
    string Wording,
    string? Detail = null);

/// <summary>
/// The outcome for one current question or answer. <see cref="Kind"/> is one of conflict,
/// new-id-lookalike, wording-changed, not-comparable, new-id, unchanged.
/// </summary>
public record HtmlIdentityEntry(
    string Level,                 // "question" or "answer"
    string? QuestionId,           // for an answer: the question id it belongs to
    string Kind,
    bool Flagged,
    HtmlIdentityItem Current,
    HtmlIdentityItem? SameId,
    double? SameIdScore,
    IReadOnlyList<HtmlIdentityItem> Candidates,
    double? CandidateScore,
    HtmlIdentityItem? Closest,
    double? ClosestScore,
    string Summary,
    IReadOnlyList<string> Notes);

/// <summary>A previous id the current template no longer has, and the current ids whose wording points to it.</summary>
public record HtmlIdentityRetired(
    string Level,
    string? QuestionId,
    HtmlIdentityItem Previous,
    IReadOnlyList<string> ClaimedBy);

/// <summary>An id that could not take part in the comparison.</summary>
public record HtmlIdentityUnusable(
    string Level,
    string? QuestionId,
    string Template,              // "this year" or "last year"
    int Row,
    string? Id,
    string Reason);
