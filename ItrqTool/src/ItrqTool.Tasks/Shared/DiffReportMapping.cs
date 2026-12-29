using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;

namespace ItrqTool.Tasks.Shared;

/// <summary>Maps the shared parts of a diff result to the report data.</summary>
public static class DiffReportMapping
{
    public static IReadOnlyList<HtmlDiffCell> Cells(IEnumerable<DiffCell> cells)
        => cells.Where(c => !c.RulesOnly || c.Rules.HasAny).Select(c => new HtmlDiffCell(c.Role, c.Address, c.Text, c.Rules.DvDisplay, c.Rules.CfDisplay)).ToList();

    public static IReadOnlyList<HtmlDiffCellChange> Changes(IEnumerable<DiffCellChange> changes)
        => changes.Select(c => new HtmlDiffCellChange(
            c.Role,
            c.Old?.Address, c.New?.Address,
            c.Old?.Text, c.New?.Text,
            CellRules.DvDisplays(c.Old?.Rules, c.New?.Rules).Previous, CellRules.DvDisplays(c.Old?.Rules, c.New?.Rules).Current,
            CellRules.CfDisplays(c.Old?.Rules, c.New?.Rules).Previous, CellRules.CfDisplays(c.Old?.Rules, c.New?.Rules).Current,
            c.TextChanged, c.DvChanged, c.CfChanged)).ToList();

    public static IEnumerable<HtmlDiffRename> Renames(string kind, IEnumerable<HeaderRename> renames)
        => renames.Select(r => new HtmlDiffRename(kind, r.OldName, r.NewName, r.Questions));

    /// <summary>The other year's name of a section or chapter; null when it is the same.</summary>
    public static string? IfDifferent(string name, string other) => DiffText.Same(name, other) ? null : name;

    /// <summary>The messages for what a diff could not or does not compare: unreadable lists warn, the rest informs.</summary>
    public static IEnumerable<TaskMessage> Messages(IEnumerable<string> warnings, IEnumerable<string> notices)
        => warnings.Select(w => new TaskMessage(MessageSeverity.Warning, w, DateTimeOffset.Now))
            .Concat(notices.Select(n => new TaskMessage(MessageSeverity.Info, n, DateTimeOffset.Now)));
}
