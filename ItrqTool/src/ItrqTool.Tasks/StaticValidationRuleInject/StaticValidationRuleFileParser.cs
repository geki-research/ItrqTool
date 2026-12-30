using System.Globalization;
using System.Text.Json;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using static ItrqTool.Tasks.Shared.StrictJson;

namespace ItrqTool.Tasks.StaticValidationRuleInject;

/// <param name="Index">0-based position in its sheet's <c>rules</c> array.</param>
/// <param name="Address">Upper-case, top-left-first A1 text of <paramref name="Range"/>.</param>
/// <param name="Rule">The rule in the reader/writer vocabulary; null clears the range's rule.</param>
public sealed record StaticValidationRuleItem(int Index, string Address, A1Range Range, DvRuleSpec? Rule);

/// <param name="Index">0-based position in the <c>sheets</c> array.</param>
public sealed record StaticValidationRuleSheet(int Index, string SheetName, IReadOnlyList<StaticValidationRuleItem> Rules);

/// <summary>On any error <see cref="Sheets"/> is empty: a rules file is used whole or not at all.</summary>
public sealed record StaticValidationRuleParseResult(
    IReadOnlyList<StaticValidationRuleSheet> Sheets, IReadOnlyList<string> Errors);

/// <summary>
/// Strict, fail-loud parser for the StaticValidationRuleInject rules file:
/// <code>{ "sheets": [ { "sheetName": "RLE", "rules": [ { "address": "G2:G40", "rule": { "type": "list", "values": ["Yes", "No"] } } ] } ] }</code>
/// Every problem is collected so the user sees them all at once. Property names match case-insensitively;
/// <c>type</c> and <c>operator</c> names are exact lowerCamel and map 1:1 to the ClosedXML names the reader
/// reports (<c>wholeNumber</c> → WholeNumber, <c>equalOrLessThan</c> → EqualOrLessThan). Bounds are typed and
/// converted to Excel's formula text (dates as serials, times as day fractions, inline lists quoted).
/// <c>"rule": null</c> clears; there is deliberately no <c>anyValue</c> type (no AnyValue records are written).
/// </summary>
public static class StaticValidationRuleFileParser
{
    /// <summary>Every cell of an item is read (existing-value and clear checks), so items are capped.</summary>
    public const int MaxCellsPerItem = 100_000;

    /// <summary>Excel's limit for the text of an inline list (the items joined by commas).</summary>
    public const int MaxInlineListLength = 255;

    private static readonly string[] RootProperties  = ["sheets"];
    private static readonly string[] SheetProperties = ["sheetName", "rules", "comment"];
    private static readonly string[] ItemProperties  = ["address", "rule", "comment"];
    private static readonly string[] RuleProperties  = ["type", "operator", "min", "max", "values", "source", "formula"];

    private enum BoundKind { Integer, NonNegativeInteger, Number, Date, Time }

    private sealed record RuleType(string Excel, BoundKind? Bounds);

    private static readonly Dictionary<string, RuleType> Types = new(StringComparer.Ordinal)
    {
        ["wholeNumber"] = new("WholeNumber", BoundKind.Integer),
        ["decimal"]     = new("Decimal", BoundKind.Number),
        ["textLength"]  = new("TextLength", BoundKind.NonNegativeInteger),
        ["date"]        = new("Date", BoundKind.Date),
        ["time"]        = new("Time", BoundKind.Time),
        ["list"]        = new("List", null),
        ["custom"]      = new("Custom", null),
    };

    private static readonly Dictionary<string, string> Operators = new(StringComparer.Ordinal)
    {
        ["between"]            = "Between",
        ["notBetween"]         = "NotBetween",
        ["equalTo"]            = "EqualTo",
        ["notEqualTo"]         = "NotEqualTo",
        ["greaterThan"]        = "GreaterThan",
        ["lessThan"]           = "LessThan",
        ["equalOrGreaterThan"] = "EqualOrGreaterThan",
        ["equalOrLessThan"]    = "EqualOrLessThan",
    };

    public static StaticValidationRuleParseResult Parse(string json)
    {
        var errors = new List<string>();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return new([], [$"The rules file is not valid JSON: {ex.Message}"]);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new([], [$"The rules file must be a JSON object with a 'sheets' array, got {Describe(root)}."]);

            var rootPropErrors = new List<string>();
            var rootProps = ReadProperties(root, RootProperties, rootPropErrors);
            errors.AddRange(rootPropErrors.Select(e => $"rules file: {e}"));
            if (!rootProps.TryGetValue("sheets", out var sheetsEl))
                errors.Add("rules file: property 'sheets' is missing.");
            else if (sheetsEl.ValueKind != JsonValueKind.Array)
                errors.Add($"rules file: 'sheets' must be an array, got {Describe(sheetsEl)}.");
            else if (sheetsEl.GetArrayLength() == 0)
                errors.Add("rules file: 'sheets' is empty; name at least one sheet.");
            else
            {
                var sheets = new List<StaticValidationRuleSheet>();
                var sheetIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var i = 0;
                foreach (var sheetEl in sheetsEl.EnumerateArray())
                {
                    var sheet = ParseSheet(sheetEl, i, sheetIndexByName, errors);
                    if (sheet is not null) sheets.Add(sheet);
                    i++;
                }
                if (errors.Count == 0) return new(sheets, errors);
            }
            return new([], errors);
        }
    }

    private static StaticValidationRuleSheet? ParseSheet(
        JsonElement sheetEl, int index, Dictionary<string, int> sheetIndexByName, List<string> errors)
    {
        var where = $"sheets[{index}]";
        if (sheetEl.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{where}: must be an object with 'sheetName' and 'rules', got {Describe(sheetEl)}.");
            return null;
        }

        var propErrors = new List<string>();
        var props = ReadProperties(sheetEl, SheetProperties, propErrors);

        string? sheetName = null;
        if (!props.TryGetValue("sheetName", out var nameEl))
            errors.Add($"{where}: property 'sheetName' is missing.");
        else if (nameEl.ValueKind != JsonValueKind.String)
            errors.Add($"{where}: 'sheetName' must be a string, got {Describe(nameEl)}.");
        else if (string.IsNullOrWhiteSpace(nameEl.GetString()))
            errors.Add($"{where}: 'sheetName' is blank.");
        else
        {
            sheetName = nameEl.GetString()!;
            if (sheetIndexByName.TryGetValue(sheetName, out var first))
                errors.Add($"{where}: sheet '{sheetName}' is already named in sheets[{first}]; list each sheet once.");
            else
                sheetIndexByName[sheetName] = index;
            where = $"{where} '{sheetName}'";
        }

        errors.AddRange(propErrors.Select(e => $"{where}: {e}"));
        CheckComment(props, where, errors);

        if (!props.TryGetValue("rules", out var rulesEl))
        {
            errors.Add($"{where}: property 'rules' is missing.");
            return null;
        }
        if (rulesEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{where}: 'rules' must be an array, got {Describe(rulesEl)}.");
            return null;
        }
        if (rulesEl.GetArrayLength() == 0)
        {
            errors.Add($"{where}: 'rules' is empty; list at least one rule.");
            return null;
        }

        var items = new List<StaticValidationRuleItem>();
        var placed = new List<(int Index, A1Range Range)>();
        var k = 0;
        foreach (var itemEl in rulesEl.EnumerateArray())
        {
            var item = ParseItem(itemEl, k, where, placed, errors);
            if (item is not null) items.Add(item);
            k++;
        }

        return sheetName is null ? null : new StaticValidationRuleSheet(index, sheetName, items);
    }

    private static StaticValidationRuleItem? ParseItem(
        JsonElement itemEl, int index, string sheetWhere, List<(int Index, A1Range Range)> placed, List<string> errors)
    {
        var where = $"{sheetWhere} rules[{index}]";
        if (itemEl.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{where}: must be an object with 'address' and 'rule', got {Describe(itemEl)}.");
            return null;
        }

        var propErrors = new List<string>();
        var props = ReadProperties(itemEl, ItemProperties, propErrors);

        A1Range? range = null;
        if (!props.TryGetValue("address", out var addressEl))
            errors.Add($"{where}: property 'address' is missing.");
        else if (addressEl.ValueKind != JsonValueKind.String)
            errors.Add($"{where}: 'address' must be a string such as \"G2\" or \"G2:G40\", got {Describe(addressEl)}.");
        else if (!A1Address.TryParseRange(addressEl.GetString()!, out var r, out var addressError))
            errors.Add($"{where}: {addressError}");
        else
        {
            range = r;
            where = $"{where} ({r})";
            if (r.CellCount > MaxCellsPerItem)
                errors.Add($"{where}: the range has {r.CellCount} cells; at most {MaxCellsPerItem} are allowed per rule.");
            var hits = placed.Where(p => p.Range.Overlaps(r)).ToList();
            if (hits.Count > 0)
                errors.Add($"{where}: overlaps rules[{hits[0].Index}] ({hits[0].Range}); each cell may be named by one rule only.");
            else
                placed.Add((index, r));
        }

        errors.AddRange(propErrors.Select(e => $"{where}: {e}"));
        CheckComment(props, where, errors);

        if (!props.TryGetValue("rule", out var ruleEl))
        {
            errors.Add($"{where}: property 'rule' is missing (use \"rule\": null to remove a rule).");
            return null;
        }

        DvRuleSpec? rule = null;
        if (ruleEl.ValueKind == JsonValueKind.Null)
            rule = null;
        else if (ruleEl.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{where}: 'rule' must be an object, or null to remove the rule; got {Describe(ruleEl)}.");
            return null;
        }
        else
        {
            var ruleErrors = new List<string>();
            rule = ParseRule(ruleEl, ruleErrors);
            if (ruleErrors.Count > 0)
            {
                errors.AddRange(ruleErrors.Select(e => $"{where}: {e}"));
                return null;
            }
        }

        return range is null ? null : new StaticValidationRuleItem(index, range.Value.ToString(), range.Value, rule);
    }

    private static DvRuleSpec? ParseRule(JsonElement ruleEl, List<string> errors)
    {
        var props = ReadProperties(ruleEl, RuleProperties, errors);

        if (!props.TryGetValue("type", out var typeEl))
        {
            errors.Add($"property 'type' is missing; use one of {Names(Types.Keys)}.");
            return null;
        }
        if (typeEl.ValueKind != JsonValueKind.String)
        {
            errors.Add($"'type' must be a string, one of {Names(Types.Keys)}; got {Describe(typeEl)}.");
            return null;
        }
        var typeName = typeEl.GetString()!;
        if (!Types.TryGetValue(typeName, out var type))
        {
            errors.Add(string.Equals(typeName, "anyValue", StringComparison.OrdinalIgnoreCase)
                ? "unknown type 'anyValue'; to remove a rule use \"rule\": null."
                : $"unknown type '{typeName}'; use one of {Names(Types.Keys)}.");
            return null;
        }

        var allowed = type.Bounds is not null ? new[] { "type", "operator", "min", "max" }
                    : typeName == "list"      ? new[] { "type", "values", "source" }
                    :                           new[] { "type", "formula" };
        foreach (var p in props.Keys.Where(k => !allowed.Contains(k)))
            errors.Add($"property '{p}' does not apply to type '{typeName}'; allowed: {string.Join(", ", allowed)}.");

        var before = errors.Count;
        DvRuleSpec? rule = type.Bounds is { } bounds ? ParseBounded(type.Excel, typeName, bounds, props, errors)
                         : typeName == "list"       ? ParseList(props, errors)
                         :                            ParseCustom(props, errors);
        return errors.Count == before ? rule : null;
    }

    private static DvRuleSpec? ParseBounded(
        string excelType, string typeName, BoundKind kind, Dictionary<string, JsonElement> props, List<string> errors)
    {
        string? op = null;
        if (!props.TryGetValue("operator", out var opEl))
            errors.Add($"property 'operator' is missing; use one of {Names(Operators.Keys)}.");
        else if (opEl.ValueKind != JsonValueKind.String || !Operators.TryGetValue(opEl.GetString()!, out op))
            errors.Add($"unknown operator {(opEl.ValueKind == JsonValueKind.String ? $"'{opEl.GetString()}'" : Describe(opEl))}; use one of {Names(Operators.Keys)}.");

        var twoBounds = op is "Between" or "NotBetween";
        (string Text, double Value)? min = null, max = null;

        if (!props.TryGetValue("min", out var minEl))
            errors.Add("property 'min' is missing.");
        else
            min = ReadBound(minEl, "min", typeName, kind, errors);

        if (props.TryGetValue("max", out var maxEl))
        {
            if (op is not null && !twoBounds)
                errors.Add($"'max' applies only to operator 'between' or 'notBetween', not '{opEl.GetString()}'.");
            else
                max = ReadBound(maxEl, "max", typeName, kind, errors);
        }
        else if (twoBounds)
            errors.Add($"property 'max' is missing; operator '{opEl.GetString()}' needs 'min' and 'max'.");

        if (min is not null && max is not null && min.Value.Value > max.Value.Value)
            errors.Add($"'min' ({FormatBound(minEl)}) is greater than 'max' ({FormatBound(maxEl)}).");

        return op is null || min is null ? null : new DvRuleSpec(excelType, op, min.Value.Text, max?.Text);
    }

    private static (string Text, double Value)? ReadBound(
        JsonElement el, string name, string typeName, BoundKind kind, List<string> errors)
    {
        switch (kind)
        {
            case BoundKind.Integer:
            case BoundKind.NonNegativeInteger:
                if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt64(out var n))
                {
                    errors.Add($"'{name}' of type '{typeName}' needs a whole JSON number, got {Describe(el)}.");
                    return null;
                }
                if (kind == BoundKind.NonNegativeInteger && n < 0)
                {
                    errors.Add($"'{name}' of type '{typeName}' must not be negative, got {n}.");
                    return null;
                }
                return (n.ToString(CultureInfo.InvariantCulture), n);

            case BoundKind.Number:
                if (el.ValueKind != JsonValueKind.Number || !el.TryGetDouble(out var d) || !double.IsFinite(d))
                {
                    errors.Add($"'{name}' of type '{typeName}' needs a JSON number, got {Describe(el)}.");
                    return null;
                }
                return (d.ToString("R", CultureInfo.InvariantCulture), d);

            case BoundKind.Date:
                if (el.ValueKind != JsonValueKind.String
                    || !DateTime.TryParseExact(el.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date))
                {
                    errors.Add($"'{name}' of type 'date' needs a date in yyyy-MM-dd form, got {Describe(el)}.");
                    return null;
                }
                var serial = date.ToOADate();
                return (((long)serial).ToString(CultureInfo.InvariantCulture), serial);

            case BoundKind.Time:
                if (el.ValueKind != JsonValueKind.String
                    || !DateTime.TryParseExact(el.GetString(), ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var time))
                {
                    errors.Add($"'{name}' of type 'time' needs a time in HH:mm or HH:mm:ss form, got {Describe(el)}.");
                    return null;
                }
                var fraction = time.TimeOfDay.TotalDays;
                return (fraction.ToString("R", CultureInfo.InvariantCulture), fraction);

            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
    }

    private static DvRuleSpec? ParseList(Dictionary<string, JsonElement> props, List<string> errors)
    {
        var hasValues = props.TryGetValue("values", out var valuesEl);
        var hasSource = props.TryGetValue("source", out var sourceEl);
        if (hasValues == hasSource)
        {
            errors.Add(hasValues
                ? "type 'list' takes 'values' or 'source', not both."
                : "type 'list' needs 'values' (an array of strings) or 'source' (a range such as \"Lists!$A$1:$A$5\" or a defined name).");
            return null;
        }

        if (hasSource)
        {
            if (sourceEl.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(sourceEl.GetString()))
            {
                errors.Add($"'source' must be a non-empty string, got {Describe(sourceEl)}.");
                return null;
            }
            var source = sourceEl.GetString()!.Trim();
            if (source.StartsWith('=')) source = source[1..].Trim();
            if (DvListParser.ClassifySource(source) == DvListSourceKind.Inline)
            {
                errors.Add($"'source' '{source}' is not a range or defined name; write an inline list as 'values'.");
                return null;
            }
            // A formula over a sheet can't be checked for that sheet, and "Yes (partly),No" is a list without its quotes.
            if (DvListParser.ClassifySource(source) == DvListSourceKind.Formula
                && (source.Contains('!') || (source.Contains(',') && !source.Contains('$'))))
            {
                errors.Add($"'source' '{source}' is not a range or defined name. Write an inline list as 'values'; for a formula, " +
                    "define a name for it in the workbook and use that name.");
                return null;
            }
            return new DvRuleSpec("List", null, source, null);
        }

        if (valuesEl.ValueKind != JsonValueKind.Array || valuesEl.GetArrayLength() == 0)
        {
            errors.Add($"'values' must be a non-empty array of strings, got {(valuesEl.ValueKind == JsonValueKind.Array ? "an empty array" : Describe(valuesEl))}.");
            return null;
        }

        var before = errors.Count;
        var items = new List<string>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var j = 0;
        foreach (var v in valuesEl.EnumerateArray())
        {
            if (v.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(v.GetString()))
                errors.Add($"values[{j}] must be a non-empty string, got {Describe(v)}.");
            else
            {
                var s = v.GetString()!;
                if (s.Contains(',') || s.Contains('"') || s.Any(c => c < 0x20))
                    errors.Add($"values[{j}] '{s}' must not contain a comma, a double quote or a control character; use 'source' for such items.");
                else if (seen.TryGetValue(s.Trim(), out var firstIndex))
                    errors.Add($"values[{j}] '{s}' repeats values[{firstIndex}].");
                else
                {
                    seen[s.Trim()] = j;
                    items.Add(s);
                }
            }
            j++;
        }
        if (errors.Count > before) return null;

        var joined = string.Join(",", items);
        if (joined.Length > MaxInlineListLength)
        {
            errors.Add($"the inline list is {joined.Length} characters long; Excel allows at most {MaxInlineListLength}. Put the items in cells and use 'source'.");
            return null;
        }
        return new DvRuleSpec("List", null, $"\"{joined}\"", null);
    }

    private static DvRuleSpec? ParseCustom(Dictionary<string, JsonElement> props, List<string> errors)
    {
        if (!props.TryGetValue("formula", out var formulaEl))
        {
            errors.Add("type 'custom' needs 'formula', e.g. \"LEN(G2)>3\".");
            return null;
        }
        var formula = formulaEl.ValueKind == JsonValueKind.String ? formulaEl.GetString()!.Trim() : null;
        if (formula is not null && formula.StartsWith('=')) formula = formula[1..].Trim();
        if (string.IsNullOrEmpty(formula))
        {
            errors.Add($"'formula' must be a non-empty string, got {Describe(formulaEl)}.");
            return null;
        }
        return new DvRuleSpec("Custom", null, formula, null);
    }

    private static string FormatBound(JsonElement el)
        => el.ValueKind == JsonValueKind.String ? el.GetString()! : el.GetRawText();

    private static string Names(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"'{n}'"));
}
