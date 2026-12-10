using ItrqTool.Tasks.Shared;   // DvComparer, DvDisplayFormatter

namespace ItrqTool.Tasks.GeneralData;

/// <summary>One cell's data-validation rule, as stamped on a GD answer by the DV patcher.</summary>
public sealed record GdDvRule(
    string? Type, string? Operator, string? Formula, string? Formula2, IReadOnlyList<string>? ListValues = null);

/// <summary>
/// Messages of the GD data-validation findings (v01 and v02) that name the rule(s) involved.
/// </summary>
public static class GdDvMessages
{
    /// <summary>
    /// <c>input-cell.{role}.not-conformant</c>. The value is checked against the response's own rule;
    /// the message names it. When the template's rule differs (reported on its own by
    /// <c>validation-rule-changed</c>) both are shown. With no template counterpart only the
    /// response's rule is shown.
    /// </summary>
    public static string NotConformant(string value, string cell, GdDvRule response, GdDvRule? template)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (template is null || !Differ(template, response))
            return $"Value '{value}' at {cell} is not allowed by the data-validation rule: {Describe(response)}.";

        return $"Value '{value}' at {cell} is not allowed by the data-validation rule. {ExpectedActual(template, response)}";
    }

    /// <summary><c>constraint.{role}.validation-rule-changed</c>: the template's and the response's rule.</summary>
    public static string RuleChanged(string cell, GdDvRule response, GdDvRule template)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(template);
        return $"Data-validation rule at {cell} differs from the template. {ExpectedActual(template, response)}";
    }

    /// <summary>
    /// Readable rule: a List shows its resolved values when known (otherwise its source, e.g. a range
    /// reference); anything else uses the shared diff-report formatter.
    /// </summary>
    public static string Describe(GdDvRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        if (string.Equals(rule.Type, "List", StringComparison.OrdinalIgnoreCase) && rule.ListValues is { Count: > 0 })
            return "List: " + string.Join(" | ", rule.ListValues);

        var text = DvDisplayFormatter.FormatFull(rule.Type, rule.Operator, rule.Formula, rule.Formula2);
        return text == "—" ? "no rule" : text;
    }

    private static bool Differ(GdDvRule template, GdDvRule response) =>
        DvComparer.IsDvChangedFull(
            template.Type, template.Operator, template.Formula, template.Formula2,
            response.Type, response.Operator, response.Formula, response.Formula2);

    // When the readable forms coincide (e.g. the rules differ only in list spacing or in a field the
    // readable form omits) the raw fields are shown, so the difference stays visible.
    private static string ExpectedActual(GdDvRule template, GdDvRule response)
    {
        var expected = Describe(template);
        var actual   = Describe(response);
        if (expected == actual)
            (expected, actual) = (Raw(template), Raw(response));
        return $"Expected (template): {expected}. Actual (response): {actual}.";
    }

    private static string Raw(GdDvRule r) =>
        $"type {Show(r.Type)}, operator {Show(r.Operator)}, formula1 {Show(r.Formula)}, formula2 {Show(r.Formula2)}";

    private static string Show(string? s) => s is null ? "(none)" : $"'{s}'";
}
