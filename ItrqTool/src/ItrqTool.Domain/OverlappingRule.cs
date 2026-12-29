namespace ItrqTool.Domain;

/// <summary>
/// Cells with two different data-validation rules. Excel can store that, but it enforces only the rule that comes first in
/// the file. <see cref="Range"/> is an A1 cell or range on <see cref="SheetName"/>.
/// </summary>
public sealed record OverlappingRule(string SheetName, string Range, DvRuleSpec Enforced, DvRuleSpec Ignored);
