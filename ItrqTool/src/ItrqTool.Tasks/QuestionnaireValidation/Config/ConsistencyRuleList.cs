using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

// ── ConsistencyRuleList — rules between the numeric answers of one sheet ──
//
// An OPTIONAL file, named by the validation node's parameter consistencyRulesFullFilename (GD and RLQ
// validation, ConsistencyRuleParameter). Each rule compares two sides, each an answer or a calculation
// over answers (ConsistencyExpression); ConsistencyRuleCheck reports the violated ones.
//
//   { "questionnaire": "rlq", "version": "v02", "comment": "…",
//     "rules": [ { "left": "[R-SY-07]", "relation": ">=", "right": "[R-SY-07-01]",
//                  "tolerance": 0.005, "severity": "Error", "reason": "…", "comment": "…" } ] }
//
// questionnaire/version mirror the structure file the CURRENT response is checked against. Answer ids
// are those of AllowedEmptyAnswerList: "qid:answerId" (GD) or the bare qid (RLQ). "reason" is shown in
// the finding; "comment" (on a rule, and one for the file) is for the file's maintainer and shown nowhere.
// The task additionally requires every used id to be a numeric answer of the empty template
// (TemplateProblems), so a typo cannot silently switch a rule off.
public sealed class ConsistencyRuleList
{
    private ConsistencyRuleList(IReadOnlyList<ConsistencyRule> rules) => Rules = rules;

    /// <summary>The rules in file order.</summary>
    public IReadOnlyList<ConsistencyRule> Rules { get; }

    /// <summary>
    /// Loads <paramref name="json"/> strictly and validates it against the structure the current response is
    /// checked against (<paramref name="structure"/>: questionnaire + version). Every problem is reported.
    /// </summary>
    /// <exception cref="ConfigException">The file is unparseable, null, or invalid.</exception>
    public static ConsistencyRuleList Load(string json, WorksheetSchemaRef structure)
    {
        var rules = new List<ConsistencyRule>();
        ConfigLoader.Load<ConsistencyRuleFile>(json, file => Validate(file, structure, rules));
        return new ConsistencyRuleList(rules);
    }

    /// <summary>
    /// What is wrong with the ids the rules use, given every answer of the empty template with its
    /// data-validation type: ids the template does not have, and answers that are not numeric there.
    /// </summary>
    public IReadOnlyList<string> TemplateProblems(IEnumerable<(string Key, string? DvType)> templateAnswers)
    {
        ArgumentNullException.ThrowIfNull(templateAnswers);
        var dvTypeOf = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, dvType) in templateAnswers)
            dvTypeOf.TryAdd(key, dvType);

        var ids        = Rules.SelectMany(r => r.AnswerIds).Distinct(StringComparer.Ordinal).ToList();
        var unknown    = ids.Where(id => !dvTypeOf.ContainsKey(id)).ToList();
        var notNumeric = ids.Where(id => dvTypeOf.TryGetValue(id, out var type) && !IsNumeric(type)).ToList();

        var problems = new List<string>();
        if (unknown.Count > 0)
            problems.Add($"not in the empty template: {string.Join(", ", unknown)}");
        if (notNumeric.Count > 0)
            problems.Add("not a numeric answer (WholeNumber or Decimal) in the empty template: " +
                         $"{string.Join(", ", notNumeric)}");
        return problems;
    }

    private static bool IsNumeric(string? dvType) =>
        string.Equals(dvType, "WholeNumber", StringComparison.OrdinalIgnoreCase)
        || string.Equals(dvType, "Decimal", StringComparison.OrdinalIgnoreCase);

    // Returns every problem; the well-formed rules are added to <paramref name="rules"/>.
    private static List<string> Validate(
        ConsistencyRuleFile file, WorksheetSchemaRef structure, List<ConsistencyRule> rules)
    {
        var errors = new List<string>();

        if (!string.Equals(file.Questionnaire, structure.Questionnaire, StringComparison.Ordinal))
            errors.Add($"questionnaire must be '{structure.Questionnaire}' to match the structure file (found {Show(file.Questionnaire)}).");
        if (!string.Equals(file.Version, structure.Version, StringComparison.Ordinal))
            errors.Add($"version must be '{structure.Version}' to match the structure file (found {Show(file.Version)}).");

        if (file.Rules is null)
        {
            errors.Add("rules is required (use [] for none).");
            return errors;
        }

        var firstIndexOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < file.Rules.Count; i++)
        {
            if (ToRule(file.Rules[i], $"rules[{i}]", errors) is not { } rule)
                continue;
            var key = $"{rule.Left} {rule.Relation} {rule.Right}";
            if (firstIndexOf.TryAdd(key, i))
                rules.Add(rule);
            else
                errors.Add($"rules[{i}] repeats rules[{firstIndexOf[key]}].");
        }
        return errors;
    }

    // The validated rule, or null after adding its problems to errors.
    private static ConsistencyRule? ToRule(ConsistencyRuleSpec? spec, string where, List<string> errors)
    {
        if (spec is null)
        {
            errors.Add($"{where} must not be null.");
            return null;
        }

        var problems = new List<string>();
        var left  = Side(spec.Left,  $"{where}.left",  problems);
        var right = Side(spec.Right, $"{where}.right", problems);
        if (left is not null && right is not null && left.AnswerIds.Count + right.AnswerIds.Count == 0)
            problems.Add($"{where} uses no answer id.");

        ConsistencyRelation? relation = spec.Relation?.Trim() switch
        {
            ">="                => ConsistencyRelation.GreaterOrEqual,
            "<="                => ConsistencyRelation.LessOrEqual,
            "="                 => ConsistencyRelation.Equal,
            "!="                => ConsistencyRelation.NotEqual,
            "bothZeroOrNeither" => ConsistencyRelation.BothZeroOrNeither,
            _                   => null,
        };
        if (relation is null)
            problems.Add($"{where}.relation must be one of >=, <=, =, !=, bothZeroOrNeither (found {Show(spec.Relation)}).");

        if (spec.Tolerance is < 0)
            problems.Add($"{where}.tolerance must be >= 0.");

        FindingEvaluation? severity = null;
        if (spec.Severity is not null)
        {
            if (SeverityOverridesParameter.TryParseSeverity(spec.Severity.Trim(), out var parsed))
                severity = parsed;
            else
                problems.Add($"{where}.severity '{spec.Severity}' is not a severity " +
                             $"({string.Join(", ", Enum.GetNames<FindingEvaluation>())}).");
        }

        if (problems.Count > 0)
        {
            errors.AddRange(problems);
            return null;
        }
        return new ConsistencyRule(
            left!, relation!.Value, right!, spec.Tolerance ?? ConsistencyRule.DefaultTolerance, severity,
            string.IsNullOrWhiteSpace(spec.Reason) ? null : spec.Reason.Trim());
    }

    private static ConsistencyExpression? Side(string? text, string where, List<string> problems)
    {
        var side = ConsistencyExpression.TryParse(text, out var error);
        if (side is null)
            problems.Add(string.IsNullOrWhiteSpace(text) ? $"{where} {error}." : $"{where} '{text}': {error}.");
        return side;
    }

    private static string Show(string? value) => value is null ? "nothing" : $"'{value}'";
}

/// <summary>How the two sides of a <see cref="ConsistencyRule"/> must relate.</summary>
public enum ConsistencyRelation { GreaterOrEqual, LessOrEqual, Equal, NotEqual, BothZeroOrNeither }

/// <summary>One validated rule. <see cref="Severity"/> null: the finding's usual severity applies.</summary>
public sealed record ConsistencyRule(
    ConsistencyExpression Left,
    ConsistencyRelation Relation,
    ConsistencyExpression Right,
    double Tolerance,
    FindingEvaluation? Severity,
    string? Reason)
{
    /// <summary>Two values that differ by no more than this count as equal (amounts have two decimals).</summary>
    public const double DefaultTolerance = 0.005;

    /// <summary>The answer ids of both sides, in order of appearance, each once.</summary>
    public IReadOnlyList<string> AnswerIds { get; } =
        Left.AnswerIds.Concat(Right.AnswerIds).Distinct(StringComparer.Ordinal).ToList();
}

/// <summary>The rule file as written (see <see cref="ConsistencyRuleList"/>).</summary>
public sealed class ConsistencyRuleFile
{
    public string? Questionnaire { get; init; }
    public string? Version { get; init; }
    /// <summary>For the file's maintainer; not used.</summary>
    public string? Comment { get; init; }
    public IReadOnlyList<ConsistencyRuleSpec?>? Rules { get; init; }
}

/// <summary>One rule as written.</summary>
public sealed class ConsistencyRuleSpec
{
    public string? Left { get; init; }
    public string? Relation { get; init; }
    public string? Right { get; init; }
    public double? Tolerance { get; init; }
    public string? Severity { get; init; }
    /// <summary>Shown to the reader of the checklist.</summary>
    public string? Reason { get; init; }
    /// <summary>For the file's maintainer; not used.</summary>
    public string? Comment { get; init; }
}
