using System.Text.RegularExpressions;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.IdentityCheck;

/// <summary>
/// Compares the identified items of this year's empty template with last year's, id first. A pure function:
/// no IO, no configuration beyond the lookalike threshold.
/// </summary>
/// <remarks>
/// Unlike <see cref="AlignmentEngine"/> there is no one-to-one text assignment and no section or number
/// bonus. Distinct questions can be almost identical (RLQ "number 1 / number 2 main reason …" score 0.995;
/// GD repeats one question text over several ids), so a text matcher would pair them wrongly. Instead a
/// previous item whose id continues with an identical compared text is <em>settled</em>: it keeps its id and
/// is never offered as a lookalike. Only the remaining previous items can explain a changed or new id.
/// <list type="number">
/// <item>Same id, identical <see cref="IdentityItem.MatchText"/> (Ordinal) → Unchanged.</item>
/// <item>Same id, different text: the best unsettled previous item with another id scores at least the
/// threshold and better than the id's own previous item → Conflict (Swapped when that item's id, in turn,
/// points back). Otherwise a different <see cref="IdentityItem.Wording"/> → WordingChanged; an identical
/// wording (only the GD answers' types differ, reported at the answer level) → Unchanged.</item>
/// <item>New id: the best unsettled previous item scores at least the threshold → NewIdLookalike; otherwise
/// NewId, with the closest previous item for information.</item>
/// </list>
/// Ties keep every best candidate, ordered by same number, then same section, then row.
/// Scores are <see cref="TextSimilarity.Score"/> (normalised Levenshtein) of the compared texts.
/// </remarks>
public static class IdentityCheckEngine
{
    public const double DefaultLookalikeThreshold = 0.80;

    private const double TieTolerance = 1e-9;

    public static IdentityCheckResult Compare(
        IReadOnlyList<IdentityItem> current,
        IReadOnlyList<IdentityItem> previous,
        double lookalikeThreshold = DefaultLookalikeThreshold,
        IReadOnlyList<UnusableId>? knownUnusable = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(previous);
        if (double.IsNaN(lookalikeThreshold) || lookalikeThreshold < 0 || lookalikeThreshold > 1)
            throw new ArgumentOutOfRangeException(nameof(lookalikeThreshold), "Must be between 0 and 1.");

        var unusable = new List<UnusableId>(knownUnusable ?? []);
        var cur = Classify(current, IdentitySide.Current, unusable);
        var prv = Classify(previous, IdentitySide.Previous, unusable);

        // Ids the previous template has but cannot be used: a current item with such an id is not comparable.
        var previousUnusableIds = unusable
            .Where(u => u.Side == IdentitySide.Previous && !string.IsNullOrWhiteSpace(u.Id))
            .Select(u => u.Id!)
            .ToHashSet(StringComparer.Ordinal);

        var settled = new HashSet<IdentityItem>(ReferenceEqualityComparer.Instance);
        foreach (var c in cur.Valid)
            if (prv.ById.TryGetValue(c.Id!, out var p) && string.Equals(c.MatchText, p.MatchText, StringComparison.Ordinal))
                settled.Add(p);
        var unsettled = prv.Valid.Where(p => !settled.Contains(p)).ToList();

        var scoreCache = new Dictionary<(IdentityItem, IdentityItem), double>();
        double Score(IdentityItem a, IdentityItem b)
        {
            if (!scoreCache.TryGetValue((a, b), out var s))
                scoreCache[(a, b)] = s = TextSimilarity.Score(a.MatchText, b.MatchText);
            return s;
        }

        // First pass: one provisional outcome per current item.
        var matches = new List<IdentityMatch>(current.Count);
        foreach (var c in current)
        {
            if (!cur.ValidSet.Contains(c))
                continue;   // blank, duplicated or without wording: listed under Unusable only

            if (previousUnusableIds.Contains(c.Id!))
            {
                matches.Add(Plain(c, IdentityStatus.NotComparable));
                continue;
            }

            if (prv.ById.TryGetValue(c.Id!, out var same))
            {
                if (string.Equals(c.MatchText, same.MatchText, StringComparison.Ordinal))
                {
                    matches.Add(Plain(c, IdentityStatus.Unchanged) with { SameId = same, SameIdScore = 1.0 });
                    continue;
                }

                var sameScore = Score(c, same);
                var (best, bestScore) = Best(c, unsettled.Where(p => !ReferenceEquals(p, same)), Score);
                if (best.Count > 0 && bestScore >= lookalikeThreshold && bestScore > sameScore)
                {
                    matches.Add(Plain(c, IdentityStatus.Conflict) with
                    {
                        SameId = same, SameIdScore = sameScore, Candidates = best, CandidateScore = bestScore,
                    });
                    continue;
                }

                var wordingChanged = !string.Equals(c.Wording, same.Wording, StringComparison.Ordinal);
                matches.Add(Plain(c, wordingChanged ? IdentityStatus.WordingChanged : IdentityStatus.Unchanged) with
                {
                    SameId = same,
                    SameIdScore = wordingChanged ? TextSimilarity.Score(c.Wording, same.Wording) : 1.0,
                    OnlySpacingOrCase = wordingChanged && Loose(c.Wording) == Loose(same.Wording),
                });
                continue;
            }

            var (look, lookScore) = Best(c, unsettled, Score);
            if (look.Count > 0 && lookScore >= lookalikeThreshold)
            {
                matches.Add(Plain(c, IdentityStatus.NewIdLookalike) with
                {
                    Candidates = look, CandidateScore = lookScore,
                    IdsDifferOnlyInSpacingOrCase = look.Any(p => LooseId(p.Id) == LooseId(c.Id)),
                });
                continue;
            }

            var (closest, closestScore) = Best(c, prv.Valid, Score);
            matches.Add(Plain(c, IdentityStatus.NewId) with
            {
                Closest = closest.FirstOrDefault(), ClosestScore = closest.Count > 0 ? closestScore : null,
            });
        }

        // Second pass: a conflict whose candidate's id points back at this item's id is a swap.
        var byCurrentId = matches
            .Where(m => m.Current.Id is not null && cur.ValidSet.Contains(m.Current))
            .ToDictionary(m => m.Current.Id!, StringComparer.Ordinal);
        for (var i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            if (m.Status != IdentityStatus.Conflict) continue;
            var swapped = m.Candidates.Any(cand =>
                byCurrentId.TryGetValue(cand.Id!, out var other)
                && other.Status == IdentityStatus.Conflict
                && other.Candidates.Any(oc => string.Equals(oc.Id, m.Current.Id, StringComparison.Ordinal)));
            if (swapped)
                matches[i] = m with { Swapped = true };
        }

        // Retired ids: valid previous ids the current template no longer has.
        var claims = matches
            .Where(m => m.Status is IdentityStatus.Conflict or IdentityStatus.NewIdLookalike)
            .SelectMany(m => m.Candidates.Select(p => (Previous: p, By: m.Current.Id!)))
            .ToLookup(x => x.Previous, x => x.By, ReferenceEqualityComparer.Instance);
        var currentIds = current.Where(c => !string.IsNullOrWhiteSpace(c.Id)).Select(c => c.Id!).ToHashSet(StringComparer.Ordinal);
        var retired = prv.Valid
            .Where(p => !currentIds.Contains(p.Id!))
            .Select(p => new RetiredId(p, claims[p].ToList()))
            .ToList();

        return new IdentityCheckResult(matches, retired, unusable);
    }

    private static IdentityMatch Plain(IdentityItem c, IdentityStatus status) =>
        new(c, status, null, null, [], null, false, false, false, null, null);

    // Every candidate tied for the best score, ordered by same number, same section, then row.
    private static (IReadOnlyList<IdentityItem> Items, double Score) Best(
        IdentityItem c, IEnumerable<IdentityItem> candidates, Func<IdentityItem, IdentityItem, double> score)
    {
        var scored = candidates.Select(p => (Item: p, Score: score(c, p))).ToList();
        if (scored.Count == 0)
            return ([], 0);
        var top = scored.Max(s => s.Score);
        var best = scored
            .Where(s => s.Score >= top - TieTolerance)
            .Select(s => s.Item)
            .OrderBy(p => string.Equals(p.Number, c.Number, StringComparison.Ordinal) && c.Number is not null ? 0 : 1)
            .ThenBy(p => string.Equals(p.Section, c.Section, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(p => p.Row)
            .ToList();
        return (best, top);
    }

    // Blank → Blank; the same id twice in one template → Duplicate (every row); no wording → NoWording.
    private static Classification Classify(IReadOnlyList<IdentityItem> items, IdentitySide side, List<UnusableId> unusable)
    {
        var counts = items.Where(i => !string.IsNullOrWhiteSpace(i.Id))
            .GroupBy(i => i.Id!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var valid = new List<IdentityItem>();
        var byId = new Dictionary<string, IdentityItem>(StringComparer.Ordinal);
        foreach (var i in items)
        {
            UnusableReason? reason =
                string.IsNullOrWhiteSpace(i.Id) ? UnusableReason.Blank
                : counts[i.Id] > 1 ? UnusableReason.Duplicate
                : string.IsNullOrWhiteSpace(i.Wording) ? UnusableReason.NoWording
                : null;
            if (reason is not null)
            {
                unusable.Add(new UnusableId(side, i.Row, i.Id, reason.Value));
                continue;
            }
            valid.Add(i);
            byId[i.Id!] = i;
        }
        return new Classification(valid, new HashSet<IdentityItem>(valid, ReferenceEqualityComparer.Instance), byId);
    }

    private sealed record Classification(
        IReadOnlyList<IdentityItem> Valid,
        HashSet<IdentityItem> ValidSet,
        Dictionary<string, IdentityItem> ById);

    private static readonly Regex WhitespaceRuns = new(@"\s+", RegexOptions.Compiled);

    private static string Loose(string s) => WhitespaceRuns.Replace(s, " ").Trim().ToLowerInvariant();

    private static string LooseId(string? id) => WhitespaceRuns.Replace(id ?? "", "").ToLowerInvariant();
}
