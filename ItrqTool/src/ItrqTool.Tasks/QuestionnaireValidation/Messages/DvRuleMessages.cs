using ItrqTool.Tasks.Shared;   // DvComparer, DvDisplayFormatter

namespace ItrqTool.Tasks.QuestionnaireValidation.Messages;

/// <summary>One cell's data-validation rule, as read from a workbook.</summary>
public sealed record DvRule(
    string? Type, string? Operator, string? Formula, string? Formula2, IReadOnlyList<string>? ListValues = null);

/// <summary>Which workbook's rule a conformance check tested the value against.</summary>
public enum DvRuleBasis
{
    /// <summary>The response's own rule (GD).</summary>
    Response,
    /// <summary>The empty template's rule (core <c>DvConformanceCell</c>, e.g. RLE).</summary>
    Template,
}

/// <summary>
/// Finding messages that name the data-validation rule(s) involved. <see cref="RuleChanged"/> is used by
/// every frozen-constraint check (core <c>FrozenConstraintCell</c>, GD's own per-answer checks and the CLQ
/// baseline); <see cref="NotConformant"/> by GD and by validators that opt in on the core conformance check
/// (<c>describeRules: true</c>, e.g. RLE).
/// </summary>
public static class DvRuleMessages
{
    /// <summary>
    /// <c>input-cell.{role}.not-conformant</c>. Names the rule the value was checked against
    /// (<paramref name="basis"/>). When the template's and the response's rules differ (reported on its
    /// own by <c>validation-rule-changed</c>) both are shown. With no template only the response's is shown.
    /// </summary>
    public static string NotConformant(
        string value, string cell, DvRule response, DvRule? template, DvRuleBasis basis = DvRuleBasis.Response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (template is null || !Differ(template, response))
        {
            var used = basis == DvRuleBasis.Template && template is not null ? template : response;
            return $"Value '{value}' at {cell} is not allowed by the data-validation rule: {Describe(used)}.";
        }

        return $"Value '{value}' at {cell} is not allowed by the data-validation rule. {ExpectedActual(template, response)}";
    }

    /// <summary>
    /// <c>constraint.{role}.validation-rule-changed</c>: the template's and the response's rule.
    /// <paramref name="subject"/> opens the sentence (the CLQ baseline says <c>Answer-cell data-validation rule</c>).
    /// </summary>
    public static string RuleChanged(
        string cell, DvRule response, DvRule template, string subject = "Data-validation rule")
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        return $"{subject} at {cell} differs from the template. {ExpectedActual(template, response)}";
    }

    /// <summary>
    /// Readable rule: a List shows its resolved values when known (otherwise its source, e.g. a range
    /// reference); anything else uses the shared diff-report formatter.
    /// </summary>
    public static string Describe(DvRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        if (string.Equals(rule.Type, "List", StringComparison.OrdinalIgnoreCase) && rule.ListValues is { Count: > 0 })
            return "List: " + string.Join(" | ", rule.ListValues);

        var text = DvDisplayFormatter.FormatFull(rule.Type, rule.Operator, rule.Formula, rule.Formula2);
        return text == "—" ? "no rule" : text;
    }

    private static bool Differ(DvRule template, DvRule response) =>
        DvComparer.IsDvChangedFull(
            template.Type, template.Operator, template.Formula, template.Formula2,
            response.Type, response.Operator, response.Formula, response.Formula2);

    // When the readable forms coincide (e.g. the rules differ only in list spacing or in a field the
    // readable form omits) the raw fields are shown, so the difference stays visible.
    private static string ExpectedActual(DvRule template, DvRule response)
    {
        var expected = Describe(template);
        var actual   = Describe(response);
        if (expected == actual)
            (expected, actual) = (Raw(template), Raw(response));
        return $"Expected (template): {expected}. Actual (response): {actual}.";
    }

    private static string Raw(DvRule r) =>
        $"type {Show(r.Type)}, operator {Show(r.Operator)}, formula1 {Show(r.Formula)}, formula2 {Show(r.Formula2)}";

    private static string Show(string? s) => s is null ? "(none)" : $"'{s}'";
}
