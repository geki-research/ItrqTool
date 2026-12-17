using FluentAssertions;
using Xunit;
using ItrqTool.Tasks.StaticValueInject;

namespace ItrqTool.Tasks.Tests.StaticValueInject;

public sealed class StaticValueFileParserTests
{
    // One-sheet, one-entry document around a raw entry JSON fragment.
    private static string OneEntry(string entryJson, string sheetName = "RLE")
        => $$"""{ "sheets": [ { "sheetName": "{{sheetName}}", "entries": [ {{entryJson}} ] } ] }""";

    private static StaticValueEntry SingleEntry(string entryJson)
    {
        var result = StaticValueFileParser.Parse(OneEntry(entryJson));
        result.Errors.Should().BeEmpty();
        return result.Sheets.Should().ContainSingle().Which.Entries.Should().ContainSingle().Subject;
    }

    private static IReadOnlyList<string> ErrorsOf(string json)
    {
        var result = StaticValueFileParser.Parse(json);
        result.Sheets.Should().BeEmpty("a file with errors is used whole or not at all");
        result.Errors.Should().NotBeEmpty();
        return result.Errors;
    }

    // ── Each type ──────────────────────────────────────────────────────────────

    [Fact]
    public void Number_IsDouble_TextIsRawLiteral()
    {
        var e = SingleEntry("""{ "address": "g2", "type": "number", "value": 0.50 }""");
        e.Should().Be(new StaticValueEntry(0, "G2", "G", 2, StaticValueType.Number, "0.50", 0.5d));
    }

    [Fact]
    public void Text_IsString()
    {
        var e = SingleEntry("""{ "address": "I2", "type": "text", "value": "Yes" }""");
        e.Type.Should().Be(StaticValueType.Text);
        e.Text.Should().Be("Yes");
        e.Native.Should().Be("Yes");
    }

    [Theory]
    [InlineData("true", "TRUE", true)]
    [InlineData("false", "FALSE", false)]
    public void Boolean_IsBool_TextIsExcelSpelling(string json, string text, bool native)
    {
        var e = SingleEntry($$"""{ "address": "K2", "type": "boolean", "value": {{json}} }""");
        e.Type.Should().Be(StaticValueType.Boolean);
        e.Text.Should().Be(text);
        e.Native.Should().Be(native);
    }

    [Fact]
    public void Date_IsDateTime()
    {
        var e = SingleEntry("""{ "address": "H5", "type": "date", "value": "2025-12-31" }""");
        e.Type.Should().Be(StaticValueType.Date);
        e.Text.Should().Be("2025-12-31");
        e.Native.Should().Be(new DateTime(2025, 12, 31));
    }

    [Fact]
    public void Empty_IsBlankText_NoNative()
    {
        var e = SingleEntry("""{ "address": "J2", "type": "empty", "value": null }""");
        e.Type.Should().Be(StaticValueType.Empty);
        e.Text.Should().BeEmpty();
        e.Native.Should().BeNull();
    }

    [Fact]
    public void Comments_AreIgnored_OnSheetAndEntry_PropertyNamesCaseInsensitive()
    {
        var json = """
            { "Sheets": [ { "SheetName": "RLE", "comment": "group note",
                            "Entries": [ { "Address": "G2", "Type": "number", "Value": 1, "Comment": "entry note" } ] } ] }
            """;
        var result = StaticValueFileParser.Parse(json);
        result.Errors.Should().BeEmpty();
        result.Sheets.Should().ContainSingle().Which.Entries.Should().ContainSingle();
    }

    [Fact]
    public void TwoSheets_KeepOrderAndIndices()
    {
        var json = """
            { "sheets": [
                { "sheetName": "RLE", "entries": [ { "address": "G2", "type": "number", "value": 1 },
                                                   { "address": "G3", "type": "number", "value": 2 } ] },
                { "sheetName": "General Data", "entries": [ { "address": "G2", "type": "text", "value": "x" } ] } ] }
            """;
        var result = StaticValueFileParser.Parse(json);
        result.Errors.Should().BeEmpty();
        result.Sheets.Select(s => (s.Index, s.SheetName, s.Entries.Count))
            .Should().Equal((0, "RLE", 2), (1, "General Data", 1));
        result.Sheets[0].Entries.Select(e => e.Index).Should().Equal(0, 1);
    }

    // ── type × JSON kind mismatches ───────────────────────────────────────────

    [Theory]
    [InlineData("number", "\"42\"", "type 'number' needs a JSON number, got string \"42\"")]
    [InlineData("number", "true", "type 'number' needs a JSON number, got true")]
    [InlineData("number", "null", "type 'number' needs a JSON number, got null")]
    [InlineData("text", "42", "type 'text' needs a JSON string, got number 42")]
    [InlineData("text", "null", "type 'text' needs a JSON string, got null")]
    [InlineData("boolean", "\"true\"", "type 'boolean' needs true or false, got string \"true\"")]
    [InlineData("boolean", "1", "type 'boolean' needs true or false, got number 1")]
    [InlineData("date", "45657", "type 'date' needs a string in yyyy-MM-dd form, got number 45657")]
    [InlineData("empty", "\"\"", "type 'empty' needs null, got string \"\"")]
    [InlineData("empty", "0", "type 'empty' needs null, got number 0")]
    [InlineData("number", "[1]", "type 'number' needs a JSON number, got an array")]
    [InlineData("text", "{\"date\":\"2025-12-31\"}", "type 'text' needs a JSON string, got an object")]
    public void Value_NotMatchingType_IsError(string type, string valueJson, string expected)
    {
        var errors = ErrorsOf(OneEntry($$"""{ "address": "G7", "type": "{{type}}", "value": {{valueJson}} }"""));
        errors.Should().ContainSingle().Which.Should().Be($"sheets[0] 'RLE' entries[0] (G7): {expected}.");
    }

    [Fact]
    public void Text_EmptyString_IsError_PointingToEmpty()
        => ErrorsOf(OneEntry("""{ "address": "G7", "type": "text", "value": "" }"""))
            .Should().ContainSingle().Which.Should().Contain("use type 'empty'");

    [Theory]
    [InlineData("2025-02-30")]
    [InlineData("31.12.2025")]
    [InlineData("2025-12-31T00:00:00")]
    public void Date_NotIsoOrInvalid_IsError(string value)
        => ErrorsOf(OneEntry($$"""{ "address": "G7", "type": "date", "value": "{{value}}" }"""))
            .Should().ContainSingle().Which.Should().Be(
                $"sheets[0] 'RLE' entries[0] (G7): '{value}' is not a valid date in yyyy-MM-dd form.");

    [Theory]
    [InlineData("Number")]
    [InlineData("string")]
    [InlineData("")]
    public void Type_UnknownOrNotLowercase_IsError_ListingAllowed(string type)
        => ErrorsOf(OneEntry($$"""{ "address": "G7", "type": "{{type}}", "value": 1 }"""))
            .Should().ContainSingle().Which.Should().Be(
                $"sheets[0] 'RLE' entries[0] (G7): unknown type '{type}'; use one of 'number', 'text', 'boolean', 'date', 'empty'.");

    [Fact]
    public void Type_NotAString_IsError()
        => ErrorsOf(OneEntry("""{ "address": "G7", "type": 1, "value": 1 }"""))
            .Should().ContainSingle().Which.Should().Contain("'type' must be a string");

    [Fact]
    public void Type_Missing_IsError()
        => ErrorsOf(OneEntry("""{ "address": "G7", "value": 1 }"""))
            .Should().ContainSingle().Which.Should().Contain("property 'type' is missing");

    [Fact]
    public void Value_Missing_IsError_EvenForEmpty()
        => ErrorsOf(OneEntry("""{ "address": "G7", "type": "empty" }"""))
            .Should().ContainSingle().Which.Should().Be(
                "sheets[0] 'RLE' entries[0] (G7): property 'value' is missing (an 'empty' entry needs \"value\": null).");

    // ── Line breaks and placeholders in text ──────────────────────────────────

    [Theory]
    [InlineData("a[[↵]]b", "a\nb")]
    [InlineData("a\\nb", "a\nb")]
    [InlineData("a\\r\\nb", "a\nb")]
    [InlineData("a\\rb", "a\nb")]
    [InlineData("a\\tb", "a\tb")]
    [InlineData("a[[↵]]b\\nc", "a\nb\nc")]
    [InlineData("a[[↵]][[↵]]b", "a\n\nb")]
    [InlineData("a↵b", "a↵b")]
    [InlineData("[x] and [y]", "[x] and [y]")]
    public void Text_LineBreaks_AreNormalisedToLf(string jsonString, string expected)
        => SingleEntry($$"""{ "address": "G7", "type": "text", "value": "{{jsonString}}" }""")
            .Text.Should().Be(expected);

    [Theory]
    [InlineData("a[[nl]]b", "unknown placeholder '[[nl]]'; the only placeholder is [[↵]].")]
    [InlineData("a[[ ↵ ]]b", "unknown placeholder '[[ ↵ ]]'; the only placeholder is [[↵]].")]
    [InlineData("a[[b", "'[[' without a closing ']]'; the only placeholder is [[↵]].")]
    [InlineData("a]]b", "']]' without an opening '[['; the only placeholder is [[↵]].")]
    [InlineData("a\\u0001b", "control character U+0001 is not allowed in a text value; use [[↵]] for a line break.")]
    public void Text_BadPlaceholderOrControlCharacter_IsError(string jsonString, string expected)
        => ErrorsOf(OneEntry($$"""{ "address": "G7", "type": "text", "value": "{{jsonString}}" }"""))
            .Should().ContainSingle().Which.Should().Be($"sheets[0] 'RLE' entries[0] (G7): {expected}");

    // ── Addresses ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("A1")]
    [InlineData("XFD1048576")]
    [InlineData("xfd1")]
    public void Address_WithinLimits_IsAccepted(string address)
        => SingleEntry($$"""{ "address": "{{address}}", "type": "number", "value": 1 }""")
            .Address.Should().Be(address.ToUpperInvariant());

    [Theory]
    [InlineData("XFE1")]
    [InlineData("A0")]
    [InlineData("A1048577")]
    [InlineData("A99999999999")]
    public void Address_OutsideWorksheet_IsError(string address)
        => ErrorsOf(OneEntry($$"""{ "address": "{{address}}", "type": "number", "value": 1 }"""))
            .Should().ContainSingle().Which.Should().Be(
                $"sheets[0] 'RLE' entries[0]: '{address}' is outside the worksheet (A1 to XFD1048576).");

    [Theory]
    [InlineData("G2:G4")]
    [InlineData("$G$2")]
    [InlineData("G")]
    [InlineData("2")]
    [InlineData("RLE!G2")]
    public void Address_NotASingleCell_IsError(string address)
        => ErrorsOf(OneEntry($$"""{ "address": "{{address}}", "type": "number", "value": 1 }"""))
            .Should().ContainSingle().Which.Should().Contain("is not a single cell address");

    [Fact]
    public void Address_NotAString_IsError()
        => ErrorsOf(OneEntry("""{ "address": 7, "type": "number", "value": 1 }"""))
            .Should().ContainSingle().Which.Should().Contain("'address' must be a string");

    [Fact]
    public void Address_Missing_IsError()
        => ErrorsOf(OneEntry("""{ "type": "number", "value": 1 }"""))
            .Should().ContainSingle().Which.Should().Be("sheets[0] 'RLE' entries[0]: property 'address' is missing.");

    [Fact]
    public void Address_DuplicateOnOneSheet_CaseInsensitive_IsError()
        => ErrorsOf("""
            { "sheets": [ { "sheetName": "RLE", "entries": [
                { "address": "G2", "type": "number", "value": 1 },
                { "address": "g2", "type": "number", "value": 2 } ] } ] }
            """).Should().ContainSingle().Which.Should().Be(
                "sheets[0] 'RLE' entries[1] (G2): address already used by entries[0] of this sheet.");

    [Fact]
    public void Address_SameOnTwoSheets_IsAllowed()
        => StaticValueFileParser.Parse("""
            { "sheets": [
                { "sheetName": "A", "entries": [ { "address": "G2", "type": "number", "value": 1 } ] },
                { "sheetName": "B", "entries": [ { "address": "G2", "type": "number", "value": 2 } ] } ] }
            """).Errors.Should().BeEmpty();

    // ── Sheets ────────────────────────────────────────────────────────────────

    [Fact]
    public void SheetName_DuplicateCaseInsensitive_IsError()
        => ErrorsOf("""
            { "sheets": [
                { "sheetName": "RLE", "entries": [ { "address": "G2", "type": "number", "value": 1 } ] },
                { "sheetName": "rle", "entries": [ { "address": "G3", "type": "number", "value": 2 } ] } ] }
            """).Should().ContainSingle().Which.Should().Be(
                "sheets[1]: sheet 'rle' is already named in sheets[0]; list each sheet once.");

    [Theory]
    [InlineData("""{ "entries": [ { "address": "G2", "type": "number", "value": 1 } ] }""", "sheets[0]: property 'sheetName' is missing.")]
    [InlineData("""{ "sheetName": 5, "entries": [ { "address": "G2", "type": "number", "value": 1 } ] }""", "sheets[0]: 'sheetName' must be a string, got number 5.")]
    [InlineData("""{ "sheetName": "  ", "entries": [ { "address": "G2", "type": "number", "value": 1 } ] }""", "sheets[0]: 'sheetName' is blank.")]
    [InlineData("""{ "sheetName": "RLE" }""", "sheets[0] 'RLE': property 'entries' is missing.")]
    [InlineData("""{ "sheetName": "RLE", "entries": {} }""", "sheets[0] 'RLE': 'entries' must be an array, got an object.")]
    [InlineData("""{ "sheetName": "RLE", "entries": [] }""", "sheets[0] 'RLE': 'entries' is empty; list at least one cell.")]
    [InlineData("""{ "sheetName": "RLE", "entries": [ 1 ] }""", "sheets[0] 'RLE' entries[0]: must be an object with 'address', 'type' and 'value', got number 1.")]
    [InlineData("""{ "sheetName": "RLE", "comment": 1, "entries": [ { "address": "G2", "type": "number", "value": 1 } ] }""", "sheets[0] 'RLE': 'comment' must be a string, got number 1.")]
    [InlineData("""{ "sheetName": "RLE", "range": "A1", "entries": [ { "address": "G2", "type": "number", "value": 1 } ] }""", "sheets[0] 'RLE': unknown property 'range'; allowed: sheetName, entries, comment.")]
    [InlineData("\"RLE\"", "sheets[0]: must be an object with 'sheetName' and 'entries', got string \"RLE\".")]
    public void Sheet_Malformed_IsError(string sheetJson, string expected)
        => ErrorsOf($$"""{ "sheets": [ {{sheetJson}} ] }""").Should().ContainSingle().Which.Should().Be(expected);

    [Theory]
    [InlineData("""{ "address": "G2", "type": "number", "valu": 1, "value": 1 }""", "sheets[0] 'RLE' entries[0] (G2): unknown property 'valu'; allowed: address, type, value, comment.")]
    [InlineData("""{ "address": "G2", "type": "number", "value": 1, "comment": false }""", "sheets[0] 'RLE' entries[0] (G2): 'comment' must be a string, got false.")]
    [InlineData("""{ "address": "G2", "type": "number", "value": 1, "Value": 2 }""", "sheets[0] 'RLE' entries[0] (G2): property 'value' is given more than once.")]
    public void Entry_Malformed_IsError(string entryJson, string expected)
        => ErrorsOf(OneEntry(entryJson)).Should().ContainSingle().Which.Should().Be(expected);

    // ── Root ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("{}", "values file: property 'sheets' is missing.")]
    [InlineData("""{ "sheets": {} }""", "values file: 'sheets' must be an array, got an object.")]
    [InlineData("""{ "sheets": [] }""", "values file: 'sheets' is empty; name at least one sheet.")]
    [InlineData("[]", "The values file must be a JSON object with a 'sheets' array, got an array.")]
    public void Root_Malformed_IsError(string json, string expected)
        => ErrorsOf(json).Should().ContainSingle().Which.Should().Be(expected);

    [Fact]
    public void Root_UnknownProperty_IsError()
        => ErrorsOf("""{ "sheets": [ { "sheetName": "RLE", "entries": [ { "address": "G2", "type": "number", "value": 1 } ] } ], "version": 1 }""")
            .Should().ContainSingle().Which.Should().Be("values file: unknown property 'version'; allowed: sheets.");

    [Theory]
    [InlineData("{ \"sheets\": [ ")]
    [InlineData("{ \"sheets\": [], }")]
    [InlineData("")]
    public void Json_Invalid_IsError(string json)
        => ErrorsOf(json).Should().ContainSingle().Which.Should().StartWith("The values file is not valid JSON:");

    // ── Collection ────────────────────────────────────────────────────────────

    [Fact]
    public void AllErrors_AreCollectedInOneResult()
    {
        var errors = ErrorsOf("""
            { "sheets": [
                { "sheetName": "RLE", "entries": [
                    { "address": "G2:G3", "type": "number", "value": 1 },
                    { "address": "G4", "type": "number", "value": "x" },
                    { "address": "G5", "type": "nope", "value": 1 } ] },
                { "sheetName": "RLE", "entries": [
                    { "address": "H2", "type": "text", "value": "a[[x]]b" } ] } ] }
            """);
        errors.Should().HaveCount(5);
        errors.Should().Contain(e => e.StartsWith("sheets[0] 'RLE' entries[0]:"));
        errors.Should().Contain(e => e.StartsWith("sheets[0] 'RLE' entries[1] (G4):"));
        errors.Should().Contain(e => e.StartsWith("sheets[0] 'RLE' entries[2] (G5):"));
        errors.Should().Contain(e => e.StartsWith("sheets[1]: sheet 'RLE' is already named"));
        errors.Should().Contain(e => e.StartsWith("sheets[1] 'RLE' entries[0] (H2): unknown placeholder"));
    }
}
