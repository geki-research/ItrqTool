using System.Text.Json;

namespace ItrqTool.Tasks.Shared;

/// <summary>
/// Helpers for the strict, error-collecting JSON parsers of the static inject files (StaticValueInject's values
/// file, StaticValidationRuleInject's rules file): case-insensitive property lookup that reports unknown and
/// repeated properties, the optional <c>comment</c> check, and the short description of a JSON value used in
/// "…, got …" messages.
/// </summary>
public static class StrictJson
{
    /// <summary>
    /// Case-insensitive property lookup keyed by the allowed (canonical) name. Unknown and repeated properties
    /// are added to <paramref name="errors"/> unprefixed: the caller adds the location once it is known.
    /// </summary>
    public static Dictionary<string, JsonElement> ReadProperties(
        JsonElement obj, string[] allowed, List<string> errors)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in obj.EnumerateObject())
        {
            var known = allowed.FirstOrDefault(a => string.Equals(a, p.Name, StringComparison.OrdinalIgnoreCase));
            if (known is null)
                errors.Add($"unknown property '{p.Name}'; allowed: {string.Join(", ", allowed)}.");
            else if (!result.TryAdd(known, p.Value))
                errors.Add($"property '{known}' is given more than once.");
        }
        return result;
    }

    /// <summary>An optional <c>comment</c> must be a string; its text is ignored.</summary>
    public static void CheckComment(Dictionary<string, JsonElement> props, string where, List<string> errors)
    {
        if (props.TryGetValue("comment", out var c) && c.ValueKind != JsonValueKind.String)
            errors.Add($"{where}: 'comment' must be a string, got {Describe(c)}.");
    }

    /// <summary>"string \"…\"", "number 42", "true", "null", "an array", … — for "got …" messages.</summary>
    public static string Describe(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.String => $"string {Excerpt(el.GetRawText())}",
        JsonValueKind.Number => $"number {el.GetRawText()}",
        JsonValueKind.True   => "true",
        JsonValueKind.False  => "false",
        JsonValueKind.Null   => "null",
        JsonValueKind.Array  => "an array",
        JsonValueKind.Object => "an object",
        _                    => el.ValueKind.ToString(),
    };

    private static string Excerpt(string s) => s.Length <= 42 ? s : s[..40] + "…\"";
}
