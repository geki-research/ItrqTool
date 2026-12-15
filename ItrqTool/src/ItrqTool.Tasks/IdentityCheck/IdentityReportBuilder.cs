using System.Globalization;
using ItrqTool.Domain.Reporting;

namespace ItrqTool.Tasks.IdentityCheck;

/// <summary>Turns engine results into the report data: ordering, summaries, notes and reason texts.</summary>
public static class IdentityReportBuilder
{
    /// <summary>One compared level: the questions (QuestionId null) or the answers of one question.</summary>
    public sealed record Level(string? QuestionId, IdentityCheckResult Result);

    public static (IReadOnlyList<HtmlIdentityEntry> Entries, IReadOnlyList<HtmlIdentityRetired> Retired, IReadOnlyList<HtmlIdentityUnusable> Unusable)
        Build(IReadOnlyList<Level> levels)
    {
        var entries = new List<(int Order, double Score, int LevelIndex, HtmlIdentityEntry Entry)>();
        var retired = new List<HtmlIdentityRetired>();
        var unusable = new List<HtmlIdentityUnusable>();

        for (var li = 0; li < levels.Count; li++)
        {
            var (questionId, result) = levels[li];
            var level = questionId is null ? "question" : "answer";
            var retiredIds = result.Retired.Select(r => r.Previous.Id!).ToHashSet(StringComparer.Ordinal);

            foreach (var m in result.Matches)
            {
                var entry = new HtmlIdentityEntry(
                    Level: level,
                    QuestionId: questionId,
                    Kind: Kind(m.Status),
                    Flagged: m.Flagged,
                    Current: Item(m.Current),
                    SameId: m.SameId is null ? null : Item(m.SameId),
                    SameIdScore: m.SameIdScore,
                    Candidates: m.Candidates.Select(Item).ToList(),
                    CandidateScore: m.CandidateScore,
                    Closest: m.Closest is null ? null : Item(m.Closest),
                    ClosestScore: m.ClosestScore,
                    Summary: Summary(m, level, retiredIds),
                    Notes: Notes(m, level));
                entries.Add((Order(m.Status), m.Status == IdentityStatus.WordingChanged ? m.SameIdScore ?? 0 : 0, li, entry));
            }

            retired.AddRange(result.Retired.Select(r => new HtmlIdentityRetired(level, questionId, Item(r.Previous), r.ClaimedBy)));
            unusable.AddRange(result.Unusable.Select(u => new HtmlIdentityUnusable(
                level, questionId, u.Side == IdentitySide.Current ? "this year" : "last year", u.Row, u.Id, Reason(u.Reason))));
        }

        var ordered = entries
            .OrderBy(e => e.Order)
            .ThenBy(e => e.Score)
            .ThenBy(e => e.LevelIndex)
            .ThenBy(e => e.Entry.Current.Row)
            .Select(e => e.Entry)
            .ToList();
        return (ordered, retired, unusable);
    }

    public static string Kind(IdentityStatus s) => s switch
    {
        IdentityStatus.Conflict       => "conflict",
        IdentityStatus.NewIdLookalike => "new-id-lookalike",
        IdentityStatus.WordingChanged => "wording-changed",
        IdentityStatus.NotComparable  => "not-comparable",
        IdentityStatus.NewId          => "new-id",
        _                             => "unchanged",
    };

    private static int Order(IdentityStatus s) => s switch
    {
        IdentityStatus.Conflict       => 0,
        IdentityStatus.NewIdLookalike => 1,
        IdentityStatus.WordingChanged => 2,
        IdentityStatus.NotComparable  => 3,
        IdentityStatus.NewId          => 4,
        _                             => 5,
    };

    private static HtmlIdentityItem Item(IdentityItem i) => new(i.Id ?? "", i.Row, i.Number, i.Section, i.Wording, i.Detail);

    // Whole percent, but never "100 %" for a score below 1 (distinct RLQ questions reach 0.995).
    internal static string Pct(double? score)
    {
        if (score is null) return "?";
        var p = score.Value * 100;
        var format = p < 100 && Math.Round(p) >= 100 ? "0.0" : "0";
        return p.ToString(format, CultureInfo.InvariantCulture) + " %";
    }

    private static string Summary(IdentityMatch m, string level, IReadOnlySet<string> retiredIds)
    {
        var what = level == "question" ? "question" : "answer";
        switch (m.Status)
        {
            case IdentityStatus.Conflict:
            {
                var c = m.Candidates[0];
                return $"The id is the same, but the {what} now fits last year's {c.Id} (row {c.Row}, {Pct(m.CandidateScore)} similar) " +
                       $"better than last year's {what} under this id ({Pct(m.SameIdScore)}). Validation and inject would " +
                       $"compare it with the {what} it replaced.";
            }
            case IdentityStatus.NewIdLookalike:
            {
                var c = m.Candidates[0];
                var state = retiredIds.Contains(c.Id!) ? "that id no longer exists" : "that id is still used, with another wording";
                return $"New id, but the wording matches last year's {c.Id} (row {c.Row}, {Pct(m.CandidateScore)} similar); {state}. " +
                       "Renumbered or mistyped id? Last year's answers would not be found.";
            }
            case IdentityStatus.WordingChanged:
                return $"The wording under this id changed since last year ({Pct(m.SameIdScore)} similar). " +
                       $"Check that it is still the same {what}.";
            case IdentityStatus.NotComparable:
                return "Last year's template has this id more than once or in a form that cannot be used, so it was not compared.";
            case IdentityStatus.NewId:
                return $"New id; no {what} of last year is similar enough.";
            default:
                return "";
        }
    }

    private static IReadOnlyList<string> Notes(IdentityMatch m, string level)
    {
        var notes = new List<string>();
        if (m.Swapped)
            notes.Add($"Swapped: this year's {m.Candidates[0].Id} carries this id's wording of last year.");
        if (m.Candidates.Count > 1)
            notes.Add($"{m.Candidates.Count} of last year's {level}s fit equally well: {string.Join(", ", m.Candidates.Select(c => c.Id))}.");
        if (m.IdsDifferOnlyInSpacingOrCase)
            notes.Add("The ids differ only in spacing or capitalisation: probably a typing error.");
        if (m.OnlySpacingOrCase)
            notes.Add("Only spacing or capitalisation differs.");
        else if (m.Status == IdentityStatus.WordingChanged && m.SameIdScore < 0.5)
            notes.Add($"Very different wording: possibly an id reused for a different {level}.");
        return notes;
    }

    private static string Reason(UnusableReason r) => r switch
    {
        UnusableReason.Blank       => "blank id",
        UnusableReason.Duplicate   => "id used more than once",
        UnusableReason.Unparseable => "id cannot be read (blank part or too many parts)",
        _                          => "no wording",
    };
}
