using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

// ── AllowedEmptyAnswerList — answers a response may legitimately leave empty ──
//
// Some answers are allowed to stay blank (e.g. they are computed from other responses). An
// OPTIONAL file, named by the validation node's parameter allowedEmptyAnswersFullFilename, lists
// them; for a listed answer the two required-input checks — answer (H) and material change (L) —
// report nothing when the cell is blank. While the answer (H) itself is blank, its requested
// explanations (K) are not required either. Every other check is unaffected, and a listed answer
// that IS filled is validated as usual, including its requested explanations.
//
// Shared by the validators that offer the list (GD v01/v02, RLQ v01/v02); the profiles apply it.
//
//   { "questionnaire": "gd", "version": "v02",
//     "allowedEmptyAnswers": [ { "answer": "G-ST-05:A-02", "reason": "sum of A-01 and A-03" },
//                              { "answer": "G-OV-03" } ] }
//
// questionnaire/version mirror the structure file the CURRENT response is checked against (the
// list only affects current-response checks). An answer is "qid:answerId", or the bare "qid" of a
// single-answer question (GD); an RLQ question has one answer, so its key is the bare qid (XrefId).
// The task additionally requires every listed answer to exist in the empty template, so a typo
// cannot silently stop protecting an answer.
public sealed class AllowedEmptyAnswerList
{
    public string? Questionnaire { get; init; }
    public string? Version { get; init; }
    public IReadOnlyList<AllowedEmptyAnswer?>? AllowedEmptyAnswers { get; init; }

    /// <summary>The listed answer keys (Ordinal). Valid only after <see cref="Validate"/> passed.</summary>
    public IReadOnlySet<string> Keys =>
        (AllowedEmptyAnswers ?? []).Select(a => a!.Answer!.Trim()).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The listed answers (in file order) that are not among <paramref name="templateAnswerKeys"/> — the
    /// answers of the empty template. Valid only after <see cref="Validate"/> passed.
    /// </summary>
    public IReadOnlyList<string> NotIn(IEnumerable<string> templateAnswerKeys)
    {
        var known = templateAnswerKeys.ToHashSet(StringComparer.Ordinal);
        return (AllowedEmptyAnswers ?? [])
            .Select(a => a!.Answer!.Trim())
            .Where(k => !known.Contains(k))
            .ToList();
    }

    /// <summary>The key of one answer: <c>qid:answerId</c>, or the bare <c>qid</c> when it has no answer id.</summary>
    public static string AnswerKey(string? qid, string? answerId) =>
        answerId is null ? qid ?? "" : $"{qid}:{answerId}";

    /// <summary>
    /// True when <paramref name="answerValue"/> is blank and the answer is listed in
    /// <paramref name="allowedEmptyAnswers"/> (<see cref="Keys"/>; null = no list), i.e. nothing is
    /// expected for it, so its requested explanations are not required either.
    /// </summary>
    public static bool IsAllowedBlank(
        IReadOnlySet<string>? allowedEmptyAnswers, string? qid, string? answerId, string? answerValue) =>
        string.IsNullOrWhiteSpace(answerValue)
        && allowedEmptyAnswers is not null
        && allowedEmptyAnswers.Contains(AnswerKey(qid, answerId));

    /// <summary>
    /// Loads <paramref name="json"/> strictly and validates it against the structure the current
    /// response is checked against (<paramref name="structure"/>: questionnaire + version).
    /// </summary>
    /// <exception cref="ConfigException">The file is unparseable, null, or invalid.</exception>
    public static AllowedEmptyAnswerList Load(string json, WorksheetSchemaRef structure) =>
        ConfigLoader.Load<AllowedEmptyAnswerList>(json, a => a.Validate(structure));

    public IReadOnlyList<string> Validate(WorksheetSchemaRef structure)
    {
        var errors = new List<string>();

        if (!string.Equals(Questionnaire, structure.Questionnaire, StringComparison.Ordinal))
            errors.Add($"questionnaire must be '{structure.Questionnaire}' to match the structure file (found {Show(Questionnaire)}).");
        if (!string.Equals(Version, structure.Version, StringComparison.Ordinal))
            errors.Add($"version must be '{structure.Version}' to match the structure file (found {Show(Version)}).");

        if (AllowedEmptyAnswers is null)
        {
            errors.Add("allowedEmptyAnswers is required (use [] for none).");
            return errors;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < AllowedEmptyAnswers.Count; i++)
        {
            var entry = AllowedEmptyAnswers[i];
            if (entry is null || string.IsNullOrWhiteSpace(entry.Answer))
            {
                errors.Add($"allowedEmptyAnswers[{i}].answer must not be empty.");
                continue;
            }
            var key = entry.Answer.Trim();
            var segments = key.Split(':');
            if (segments.Length > 2 || segments.Any(string.IsNullOrWhiteSpace) || segments.Any(s => s != s.Trim()))
            {
                errors.Add($"allowedEmptyAnswers[{i}].answer '{entry.Answer}' must be 'questionId' or 'questionId:answerId'.");
                continue;
            }
            if (!seen.Add(key))
                errors.Add($"allowedEmptyAnswers lists '{key}' more than once.");
        }
        return errors;
    }

    private static string Show(string? value) => value is null ? "nothing" : $"'{value}'";
}

/// <summary>One allowed-empty answer: its key and an optional free-text reason (audit trail).</summary>
public sealed class AllowedEmptyAnswer
{
    public string? Answer { get; init; }
    public string? Reason { get; init; }
}
