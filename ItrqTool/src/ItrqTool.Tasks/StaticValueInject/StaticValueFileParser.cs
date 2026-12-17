using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ItrqTool.Tasks.StaticValueInject;

/// <summary>The value type an entry states in its <c>type</c> property (JSON names are lowercase).</summary>
public enum StaticValueType { Number, Text, Boolean, Date, Empty }

/// <param name="Index">0-based position in its sheet's <c>entries</c> array.</param>
/// <param name="Address">Upper-case A1 address, e.g. <c>G2</c>.</param>
/// <param name="Text">The final text: the raw JSON literal for a number, <c>TRUE</c>/<c>FALSE</c>, the
/// line-break-normalised string, the ISO date, or <c>""</c> for <see cref="StaticValueType.Empty"/>.</param>
/// <param name="Native">A <c>double</c>, <c>bool</c>, <c>string</c> or <c>DateTime</c>; null for Empty.</param>
public sealed record StaticValueEntry(
    int Index, string Address, string Column, int Row, StaticValueType Type, string Text, object? Native);

/// <param name="Index">0-based position in the <c>sheets</c> array.</param>
public sealed record StaticValueSheet(int Index, string SheetName, IReadOnlyList<StaticValueEntry> Entries);

/// <summary>On any error <see cref="Sheets"/> is empty: a values file is used whole or not at all.</summary>
public sealed record StaticValueParseResult(IReadOnlyList<StaticValueSheet> Sheets, IReadOnlyList<string> Errors);

/// <summary>
/// Strict, fail-loud parser for the StaticValueInject values file:
/// <code>{ "sheets": [ { "sheetName": "RLE", "entries": [ { "address": "G2", "type": "number", "value": 42 } ] } ] }</code>
/// Every problem is collected (none stops the scan) so the user sees them all at once. Property names
/// match case-insensitively (as config files do); <c>type</c> names are exact, lowercase.
/// <see cref="JsonDocument"/> rather than typed deserialization: the <c>type</c>/<c>value</c> kind check
/// and telling a missing <c>value</c> from <c>null</c> need the raw JSON kinds.
/// </summary>
public static class StaticValueFileParser
{
    /// <summary>The one placeholder in a <c>text</c> value: a line break (written as a single LF).</summary>
    public const string LineBreakPlaceholder = "[[↵]]";

    public const int MaxRow = 1_048_576;
    public const int MaxColumnIndex = 16_384;   // XFD

    private static readonly Regex CellRegex = new(@"^([A-Za-z]{1,3})([0-9]+)$", RegexOptions.Compiled);

    private static readonly string[] RootProperties  = ["sheets"];
    private static readonly string[] SheetProperties = ["sheetName", "entries", "comment"];
    private static readonly string[] EntryProperties = ["address", "type", "value", "comment"];

    private static readonly Dictionary<string, StaticValueType> TypeNames = new(StringComparer.Ordinal)
    {
        ["number"]  = StaticValueType.Number,
        ["text"]    = StaticValueType.Text,
        ["boolean"] = StaticValueType.Boolean,
        ["date"]    = StaticValueType.Date,
        ["empty"]   = StaticValueType.Empty,
    };

    public static StaticValueParseResult Parse(string json)
    {
        var errors = new List<string>();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return Fail($"The values file is not valid JSON: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Fail($"The values file must be a JSON object with a 'sheets' array, got {Describe(root)}.");

            var rootPropErrors = new List<string>();
            var rootProps = ReadProperties(root, RootProperties, rootPropErrors);
            errors.AddRange(rootPropErrors.Select(e => $"values file: {e}"));
            if (!rootProps.TryGetValue("sheets", out var sheetsEl))
            {
                errors.Add("values file: property 'sheets' is missing.");
                return new([], errors);
            }
            if (sheetsEl.ValueKind != JsonValueKind.Array)
            {
                errors.Add($"values file: 'sheets' must be an array, got {Describe(sheetsEl)}.");
                return new([], errors);
            }
            if (sheetsEl.GetArrayLength() == 0)
            {
                errors.Add("values file: 'sheets' is empty; name at least one sheet.");
                return new([], errors);
            }

            var sheets = new List<StaticValueSheet>();
            var sheetIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var i = 0;
            foreach (var sheetEl in sheetsEl.EnumerateArray())
            {
                var sheet = ParseSheet(sheetEl, i, sheetIndexByName, errors);
                if (sheet is not null) sheets.Add(sheet);
                i++;
            }

            return errors.Count > 0 ? new([], errors) : new(sheets, errors);
        }

        static StaticValueParseResult Fail(string error) => new([], [error]);
    }

    private static StaticValueSheet? ParseSheet(
        JsonElement sheetEl, int index, Dictionary<string, int> sheetIndexByName, List<string> errors)
    {
        var where = $"sheets[{index}]";
        if (sheetEl.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{where}: must be an object with 'sheetName' and 'entries', got {Describe(sheetEl)}.");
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

        // Reported once the location is known, so the message names the sheet.
        errors.AddRange(propErrors.Select(e => $"{where}: {e}"));
        CheckComment(props, where, errors);

        if (!props.TryGetValue("entries", out var entriesEl))
        {
            errors.Add($"{where}: property 'entries' is missing.");
            return null;
        }
        if (entriesEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{where}: 'entries' must be an array, got {Describe(entriesEl)}.");
            return null;
        }
        if (entriesEl.GetArrayLength() == 0)
        {
            errors.Add($"{where}: 'entries' is empty; list at least one cell.");
            return null;
        }

        var entries = new List<StaticValueEntry>();
        var entryIndexByAddress = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var j = 0;
        foreach (var entryEl in entriesEl.EnumerateArray())
        {
            var entry = ParseEntry(entryEl, j, where, entryIndexByAddress, errors);
            if (entry is not null) entries.Add(entry);
            j++;
        }

        return sheetName is null ? null : new StaticValueSheet(index, sheetName, entries);
    }

    private static StaticValueEntry? ParseEntry(
        JsonElement entryEl, int index, string sheetWhere,
        Dictionary<string, int> entryIndexByAddress, List<string> errors)
    {
        var where = $"{sheetWhere} entries[{index}]";
        if (entryEl.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{where}: must be an object with 'address', 'type' and 'value', got {Describe(entryEl)}.");
            return null;
        }

        var propErrors = new List<string>();
        var props = ReadProperties(entryEl, EntryProperties, propErrors);

        // Address first, so every later message can name the cell.
        string? address = null, column = null;
        int row = 0;
        if (!props.TryGetValue("address", out var addressEl))
            errors.Add($"{where}: property 'address' is missing.");
        else if (addressEl.ValueKind != JsonValueKind.String)
            errors.Add($"{where}: 'address' must be a string such as \"G2\", got {Describe(addressEl)}.");
        else if (!TryParseAddress(addressEl.GetString()!, out column, out row, out var addressError))
            errors.Add($"{where}: {addressError}");
        else
        {
            address = $"{column}{row}";
            if (entryIndexByAddress.TryGetValue(address, out var first))
                errors.Add($"{where} ({address}): address already used by entries[{first}] of this sheet.");
            else
                entryIndexByAddress[address] = index;
            where = $"{where} ({address})";
        }

        // Reported once the location is known, so the message names the cell.
        errors.AddRange(propErrors.Select(e => $"{where}: {e}"));
        CheckComment(props, where, errors);

        StaticValueType? type = null;
        if (!props.TryGetValue("type", out var typeEl))
            errors.Add($"{where}: property 'type' is missing; use one of {AllowedTypeNames()}.");
        else if (typeEl.ValueKind != JsonValueKind.String)
            errors.Add($"{where}: 'type' must be a string, one of {AllowedTypeNames()}; got {Describe(typeEl)}.");
        else if (!TypeNames.TryGetValue(typeEl.GetString()!, out var t))
            errors.Add($"{where}: unknown type '{typeEl.GetString()}'; use one of {AllowedTypeNames()}.");
        else
            type = t;

        if (!props.TryGetValue("value", out var valueEl))
        {
            errors.Add($"{where}: property 'value' is missing (an 'empty' entry needs \"value\": null).");
            return null;
        }

        if (type is null) return null;
        if (!TryReadValue(type.Value, valueEl, out var text, out var native, out var valueErrors))
        {
            foreach (var e in valueErrors) errors.Add($"{where}: {e}");
            return null;
        }

        return address is null
            ? null
            : new StaticValueEntry(index, address, column!, row, type.Value, text, native);
    }

    private static bool TryReadValue(
        StaticValueType type, JsonElement el, out string text, out object? native, out List<string> errors)
    {
        text = "";
        native = null;
        errors = [];
        var name = TypeName(type);

        switch (type)
        {
            case StaticValueType.Number:
                if (el.ValueKind != JsonValueKind.Number || !el.TryGetDouble(out var d) || !double.IsFinite(d))
                {
                    errors.Add($"type '{name}' needs a JSON number, got {Describe(el)}.");
                    return false;
                }
                text = el.GetRawText();
                native = d;
                return true;

            case StaticValueType.Boolean:
                if (el.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    errors.Add($"type '{name}' needs true or false, got {Describe(el)}.");
                    return false;
                }
                var b = el.GetBoolean();
                text = b ? "TRUE" : "FALSE";
                native = b;
                return true;

            case StaticValueType.Date:
                if (el.ValueKind != JsonValueKind.String)
                {
                    errors.Add($"type '{name}' needs a string in yyyy-MM-dd form, got {Describe(el)}.");
                    return false;
                }
                var s = el.GetString()!;
                if (!DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                {
                    errors.Add($"'{s}' is not a valid date in yyyy-MM-dd form.");
                    return false;
                }
                text = s;
                native = dt;
                return true;

            case StaticValueType.Empty:
                if (el.ValueKind != JsonValueKind.Null)
                {
                    errors.Add($"type '{name}' needs null, got {Describe(el)}.");
                    return false;
                }
                return true;

            case StaticValueType.Text:
                if (el.ValueKind != JsonValueKind.String)
                {
                    errors.Add($"type '{name}' needs a JSON string, got {Describe(el)}.");
                    return false;
                }
                var raw = el.GetString()!;
                if (raw.Length == 0)
                {
                    errors.Add("type 'text' needs a non-empty string; to clear a cell use type 'empty' with value null.");
                    return false;
                }
                if (!TryNormaliseText(raw, out text, errors))
                    return false;
                native = text;
                return true;

            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }
    }

    /// <summary>
    /// Line breaks: <c>[[↵]]</c> and <c>\n</c> become LF; <c>\r</c> is dropped (<c>\r\n</c> and a lone
    /// <c>\r</c> → one LF); <c>\t</c> is kept; any other control character, an unknown <c>[[…]]</c>
    /// placeholder and a leftover <c>[[</c> / <c>]]</c> are errors (the existing placeholder grammar).
    /// </summary>
    private static bool TryNormaliseText(string raw, out string text, List<string> errors)
    {
        var before = errors.Count;
        var sb = new StringBuilder(raw.Length);
        var i = 0;
        while (i < raw.Length)
        {
            var c = raw[i];
            if (c == '\r')
            {
                sb.Append('\n');
                i += i + 1 < raw.Length && raw[i + 1] == '\n' ? 2 : 1;
                continue;
            }
            if (c < 0x20 && c != '\n' && c != '\t')
            {
                errors.Add($"control character U+{(int)c:X4} is not allowed in a text value; use {LineBreakPlaceholder} for a line break.");
                i++;
                continue;
            }
            if (c == '[' && i + 1 < raw.Length && raw[i + 1] == '[')
            {
                var close = raw.IndexOf("]]", i + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    errors.Add($"'[[' without a closing ']]'; the only placeholder is {LineBreakPlaceholder}.");
                    break;
                }
                var token = raw[i..(close + 2)];
                if (token == LineBreakPlaceholder)
                    sb.Append('\n');
                else
                    errors.Add($"unknown placeholder '{token}'; the only placeholder is {LineBreakPlaceholder}.");
                i = close + 2;
                continue;
            }
            if (c == ']' && i + 1 < raw.Length && raw[i + 1] == ']')
            {
                errors.Add($"']]' without an opening '[['; the only placeholder is {LineBreakPlaceholder}.");
                i += 2;
                continue;
            }
            sb.Append(c);
            i++;
        }

        text = sb.ToString();
        return errors.Count == before;
    }

    /// <summary>A single A1 cell within Excel's limits (A1..XFD1048576), returned upper-case.</summary>
    public static bool TryParseAddress(string address, out string column, out int row, out string error)
    {
        column = "";
        row = 0;
        error = "";
        var m = CellRegex.Match(address);
        if (!m.Success)
        {
            error = $"'{address}' is not a single cell address such as \"G2\" (ranges are not allowed).";
            return false;
        }

        column = m.Groups[1].Value.ToUpperInvariant();
        var colIndex = 0;
        foreach (var ch in column) colIndex = colIndex * 26 + (ch - 'A' + 1);
        var rowOk = int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out row)
                    && row is >= 1 and <= MaxRow;
        if (colIndex > MaxColumnIndex || !rowOk)
        {
            error = $"'{address}' is outside the worksheet (A1 to XFD{MaxRow}).";
            return false;
        }
        return true;
    }

    // Case-insensitive property lookup; reports unknown and duplicate properties (unprefixed: the caller
    // adds the location once it is known).
    private static Dictionary<string, JsonElement> ReadProperties(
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

    private static void CheckComment(Dictionary<string, JsonElement> props, string where, List<string> errors)
    {
        if (props.TryGetValue("comment", out var c) && c.ValueKind != JsonValueKind.String)
            errors.Add($"{where}: 'comment' must be a string, got {Describe(c)}.");
    }

    private static string TypeName(StaticValueType type) => TypeNames.First(kv => kv.Value == type).Key;

    private static string AllowedTypeNames() => string.Join(", ", TypeNames.Keys.Select(k => $"'{k}'"));

    private static string Describe(JsonElement el) => el.ValueKind switch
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
