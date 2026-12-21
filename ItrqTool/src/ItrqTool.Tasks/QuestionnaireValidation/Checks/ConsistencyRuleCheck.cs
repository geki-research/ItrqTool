using System.Globalization;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

/// <summary>
/// One answer as <see cref="ConsistencyRuleCheck{T}"/> sees it. <paramref name="Key"/> is
/// <see cref="AllowedEmptyAnswerList.AnswerKey"/>.
/// </summary>
public readonly record struct ConsistencyAnswerView(
    string Key, string Cell, string? Value, object? NativeValue, string? QuestionNumber, string? ProvidedBy);

/// <summary>Builds the optional last extension of the GD and RLQ profiles.</summary>
public static class ConsistencyRuleCheck
{
    /// <summary>The check for <paramref name="rules"/>, or nothing without rules (the shipped behaviour).</summary>
    public static IReadOnlyList<IExtensionCheck<T>> For<T>(
        ConsistencyRuleList? rules, Func<T, IEnumerable<ConsistencyAnswerView>> answersSelector)
        where T : class, IAlignmentIdentity =>
        rules is null ? [] : [new ConsistencyRuleCheck<T>(rules, answersSelector)];
}

// ── ConsistencyRuleCheck<T> — the configured rules between numeric answers (GD, RLQ) ──
//
// Semantic check of the CURRENT response only: each ConsistencyRule compares two answers or calculations.
// Findings (SanityCheck), at most one per rule:
//   sanity.consistency-rule.violated       >=, <=, =, != not met               Error
//   sanity.consistency-rule.zero-mismatch  one side is 0, the other is not     Error
//   sanity.consistency-rule.not-evaluable  a calculation divides by zero       Information
// A rule's own severity wins over severityOverrides for the first two (it is the more specific setting).
//
// A rule is skipped when one of its answers is blank, not a number or not in the response: those cells have
// their own findings, or may be blank (AllowedEmptyAnswerList). Numbers: the cell's native double first, else
// the invariant text WITHOUT thousands separators, so "9,1" is never read as 91.
//
// A finding covers several cells: cell addresses, question numbers and providers are listed with "; " in order
// of appearance (equal ones once, blanks left out); the question text is generic and RequestedData is the
// not-applicable text (PO decision 2026-12-21).
public sealed class ConsistencyRuleCheck<T> : IExtensionCheck<T> where T : class, IAlignmentIdentity
{
    private const string ViolatedId     = "sanity.consistency-rule.violated";
    private const string ZeroMismatchId = "sanity.consistency-rule.zero-mismatch";
    private const string NotEvaluableId = "sanity.consistency-rule.not-evaluable";

    // The question text of every finding: a rule is about several questions.
    private const string QuestionText = "Relation between several answers (see check result)";

    private readonly ConsistencyRuleList _rules;
    private readonly Func<T, IEnumerable<ConsistencyAnswerView>> _answers;

    /// <param name="rules">The configured rules.</param>
    /// <param name="answersSelector">The answers of one question (RLQ: one; GD: one per answer id).</param>
    public ConsistencyRuleCheck(ConsistencyRuleList rules, Func<T, IEnumerable<ConsistencyAnswerView>> answersSelector)
    {
        _rules   = rules           ?? throw new ArgumentNullException(nameof(rules));
        _answers = answersSelector ?? throw new ArgumentNullException(nameof(answersSelector));
    }

    public IReadOnlyList<FindingDescriptor> Descriptors { get; } =
    [
        new(ViolatedId, FindingEvaluation.Error, ValidationCheck.SanityCheck,
            "Numeric answers contradict each other: a configured rule between them is not met."),
        new(ZeroMismatchId, FindingEvaluation.Error, ValidationCheck.SanityCheck,
            "One answer is 0 and the related one is not, although both must be 0 or neither."),
        new(NotEvaluableId, FindingEvaluation.Information, ValidationCheck.SanityCheck,
            "A configured rule between numeric answers could not be evaluated because it divides by zero."),
    ];

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<T> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var answers = new Dictionary<string, (ConsistencyAnswerView View, double Number)>(StringComparer.Ordinal);
        foreach (var view in alignment.Aligned
                     .Where(a => a.WithinYear != WithinYearJoin.NotEvaluatedMalformedKey)
                     .SelectMany(a => _answers(a.Current)))
            if (TryGetNumber(view, out var number))
                answers.TryAdd(view.Key, (view, number));

        var findings = new List<ValidationFinding>();
        foreach (var rule in _rules.Rules)
            if (rule.AnswerIds.All(answers.ContainsKey) && Evaluate(rule, answers, emitter) is { } finding)
                findings.Add(finding);
        return findings;
    }

    // Null when the rule is met.
    private static ValidationFinding? Evaluate(
        ConsistencyRule rule,
        IReadOnlyDictionary<string, (ConsistencyAnswerView View, double Number)> answers,
        FindingEmitter emitter)
    {
        double ValueOf(string id) => answers[id].Number;
        string Show(string id) => $"{answers[id].View.Cell} ({Format(ValueOf(id))})";

        var left  = rule.Left.Evaluate(ValueOf);
        var right = rule.Right.Evaluate(ValueOf);
        if (left is null || right is null)
            return Emit(NotEvaluableId,
                "The rule could not be evaluated because it divides by zero: " +
                Sentence(rule.Relation, rule.Left.Render(Show), rule.Right.Render(Show)));

        if (IsMet(rule, left.Value, right.Value))
            return null;

        var finding = Emit(
            rule.Relation == ConsistencyRelation.BothZeroOrNeither ? ZeroMismatchId : ViolatedId,
            Sentence(rule.Relation, Side(rule.Left, left.Value, Show), Side(rule.Right, right.Value, Show)));
        return rule.Severity is { } severity ? finding with { Evaluation = severity } : finding;

        ValidationFinding Emit(string findingId, string result)
        {
            var views = rule.AnswerIds.Select(id => answers[id].View).ToList();
            return emitter.Emit(findingId,
                cellAddresses:  List(views.Select(v => v.Cell))!,
                questionNumber: List(views.Select(v => v.QuestionNumber)),
                questionText:   QuestionText,
                requestedData:  emitter.RequestedDataNotApplicable,
                providedBy:     List(views.Select(v => v.ProvidedBy)),
                checkResult:    rule.Reason is null ? result : $"{result} Reason: {rule.Reason}");
        }
    }

    private static bool IsMet(ConsistencyRule rule, double left, double right)
    {
        // Doubles carry a tiny rounding error, which must not decide a difference of exactly the tolerance.
        var tolerance = rule.Tolerance + 1e-12 * Math.Max(1, Math.Max(Math.Abs(left), Math.Abs(right)));
        var equal = Math.Abs(left - right) <= tolerance;
        return rule.Relation switch
        {
            ConsistencyRelation.GreaterOrEqual    => equal || left > right,
            ConsistencyRelation.LessOrEqual       => equal || left < right,
            ConsistencyRelation.Equal             => equal,
            ConsistencyRelation.NotEqual          => !equal,
            ConsistencyRelation.BothZeroOrNeither => (Math.Abs(left) <= tolerance) == (Math.Abs(right) <= tolerance),
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule.Relation, null),
        };
    }

    private static string Sentence(ConsistencyRelation relation, string left, string right) => relation switch
    {
        ConsistencyRelation.GreaterOrEqual    => $"{left} must be greater than or equal to {right}.",
        ConsistencyRelation.LessOrEqual       => $"{left} must be less than or equal to {right}.",
        ConsistencyRelation.Equal             => $"{left} must be equal to {right}.",
        ConsistencyRelation.NotEqual          => $"{left} must not be equal to {right}.",
        ConsistencyRelation.BothZeroOrNeither => $"{left} and {right} must either both be 0 or both be different from 0.",
        _ => throw new ArgumentOutOfRangeException(nameof(relation), relation, null),
    };

    // "H19 (5)"; a calculation also shows its result: "H63 (60) + H64 (30) = 90".
    private static string Side(ConsistencyExpression side, double result, Func<string, string> show) =>
        side.IsSingleValue ? side.Render(show) : $"{side.Render(show)} = {Format(result)}";

    private static bool TryGetNumber(ConsistencyAnswerView answer, out double number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(answer.Value))
            return false;
        if (answer.NativeValue is double native && double.IsFinite(native))
        {
            number = native;
            return true;
        }
        return double.TryParse(answer.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
               && double.IsFinite(number);
    }

    private static string Format(double value) => value.ToString("0.##########", CultureInfo.InvariantCulture);

    private static string? List(IEnumerable<string?> values)
    {
        var distinct = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim())
            .Distinct(StringComparer.Ordinal).ToList();
        return distinct.Count == 0 ? null : string.Join("; ", distinct);
    }
}
