using FluentAssertions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Tasks.StaticValidationRuleInject;

namespace ItrqTool.Tasks.Tests.StaticValidationRuleInject;

public sealed class StaticValidationRuleFileParserTests
{
    private static string OneItem(string itemJson, string sheetName = "RLE")
        => $$"""{ "sheets": [ { "sheetName": "{{sheetName}}", "rules": [ {{itemJson}} ] } ] }""";

    private static string OneRule(string ruleJson, string address = "G2")
        => OneItem($$"""{ "address": "{{address}}", "rule": {{ruleJson}} }""");

    private static StaticValidationRuleItem SingleItem(string json)
    {
        var result = StaticValidationRuleFileParser.Parse(json);
        result.Errors.Should().BeEmpty();
        return result.Sheets.Should().ContainSingle().Which.Rules.Should().ContainSingle().Subject;
    }

    private static IReadOnlyList<string> ErrorsOf(string json)
    {
        var result = StaticValidationRuleFileParser.Parse(json);
        result.Sheets.Should().BeEmpty("a file with errors is used whole or not at all");
        result.Errors.Should().NotBeEmpty();
        return result.Errors;
    }

    private static string SingleError(string json) => ErrorsOf(json).Should().ContainSingle().Subject;

    // ── Each type, converted to the reader/writer vocabulary ──────────────────

    public static TheoryData<string, DvRuleSpec> Rules => new()
    {
        { """{ "type": "wholeNumber", "operator": "between", "min": 1, "max": 10 }""", new("WholeNumber", "Between", "1", "10") },
        { """{ "type": "wholeNumber", "operator": "greaterThan", "min": -5 }""",      new("WholeNumber", "GreaterThan", "-5", null) },
        { """{ "type": "decimal", "operator": "notBetween", "min": 0.5, "max": 2.25 }""", new("Decimal", "NotBetween", "0.5", "2.25") },
        { """{ "type": "textLength", "operator": "equalOrLessThan", "min": 20 }""",  new("TextLength", "EqualOrLessThan", "20", null) },
        { """{ "type": "date", "operator": "between", "min": "2025-01-01", "max": "2025-12-31" }""", new("Date", "Between", "45658", "46022") },
        { """{ "type": "time", "operator": "lessThan", "min": "12:00" }""",          new("Time", "LessThan", "0.5", null) },
        { """{ "type": "time", "operator": "equalTo", "min": "06:00:00" }""",        new("Time", "EqualTo", "0.25", null) },
        { """{ "type": "list", "values": ["Yes", "No", "N/A"] }""",                  new("List", null, "\"Yes,No,N/A\"", null) },
        { """{ "type": "list", "source": "Lists!$A$1:$A$5" }""",                     new("List", null, "Lists!$A$1:$A$5", null) },
        { """{ "type": "list", "source": "INDIRECT($B$2)" }""",                      new("List", null, "INDIRECT($B$2)", null) },
        { """{ "type": "list", "source": "'Lists (2)'!$A$1:$A$5" }""",               new("List", null, "'Lists (2)'!$A$1:$A$5", null) },
        { """{ "type": "list", "source": "=AnswerList" }""",                         new("List", null, "AnswerList", null) },
        { """{ "type": "custom", "formula": "=LEN(G2)>3" }""",                       new("Custom", null, "LEN(G2)>3", null) },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void Rule_IsConvertedToTheExcelVocabulary(string ruleJson, DvRuleSpec expected)
        => SingleItem(OneRule(ruleJson)).Rule.Should().Be(expected);

    [Theory]
    [InlineData("between", "Between")]
    [InlineData("notBetween", "NotBetween")]
    [InlineData("equalTo", "EqualTo")]
    [InlineData("notEqualTo", "NotEqualTo")]
    [InlineData("greaterThan", "GreaterThan")]
    [InlineData("lessThan", "LessThan")]
    [InlineData("equalOrGreaterThan", "EqualOrGreaterThan")]
    [InlineData("equalOrLessThan", "EqualOrLessThan")]
    public void EveryOperator_MapsToItsClosedXmlName(string op, string excel)
    {
        var max = op is "between" or "notBetween" ? ", \"max\": 9" : "";
        SingleItem(OneRule($$"""{ "type": "wholeNumber", "operator": "{{op}}", "min": 1{{max}} }"""))
            .Rule!.Operator.Should().Be(excel);
    }

    [Fact]
    public void NullRule_Clears()
    {
        var item = SingleItem(OneRule("null", "K7"));
        item.Rule.Should().BeNull();
        item.Address.Should().Be("K7");
    }

    [Fact]
    public void Range_IsNormalisedTopLeftFirst_UpperCase()
    {
        var item = SingleItem(OneRule("null", "h40:g2"));
        item.Address.Should().Be("G2:H40");
        item.Range.CellCount.Should().Be(78);
    }

    [Fact]
    public void Comments_AreIgnored_PropertyNamesCaseInsensitive()
        => StaticValidationRuleFileParser.Parse("""
            { "Sheets": [ { "SheetName": "RLE", "comment": "x",
                "Rules": [ { "Address": "G2", "Comment": "y", "Rule": { "Type": "list", "Values": ["A"] } } ] } ] }
            """).Errors.Should().BeEmpty();

    // ── Type and operator names ───────────────────────────────────────────────

    [Fact]
    public void AnyValue_IsRejected_PointingToNull()
        => SingleError(OneRule("""{ "type": "anyValue" }""")).Should().Be(
            "sheets[0] 'RLE' rules[0] (G2): unknown type 'anyValue'; to remove a rule use \"rule\": null.");

    [Theory]
    [InlineData("WholeNumber")]
    [InlineData("number")]
    public void UnknownType_IsRejected_ListingAllowed(string type)
        => SingleError(OneRule($$"""{ "type": "{{type}}" }""")).Should().Be(
            $"sheets[0] 'RLE' rules[0] (G2): unknown type '{type}'; use one of 'wholeNumber', 'decimal', 'textLength', 'date', 'time', 'list', 'custom'.");

    [Fact]
    public void Type_Missing_IsError()
        => SingleError(OneRule("""{ "values": ["A"] }""")).Should().Contain("property 'type' is missing");

    [Theory]
    [InlineData("Between")]
    [InlineData("greaterOrEqual")]
    public void UnknownOperator_IsRejected(string op)
        => SingleError(OneRule($$"""{ "type": "decimal", "operator": "{{op}}", "min": 1 }""")).Should().StartWith(
            $"sheets[0] 'RLE' rules[0] (G2): unknown operator '{op}'; use one of 'between',");

    [Fact]
    public void Operator_Missing_IsError()
        => SingleError(OneRule("""{ "type": "decimal", "min": 1 }""")).Should().Contain("property 'operator' is missing");

    [Theory]
    [InlineData("""{ "type": "wholeNumber", "operator": "equalTo", "min": 1, "values": ["A"] }""", "property 'values' does not apply to type 'wholeNumber'")]
    [InlineData("""{ "type": "list", "values": ["A"], "operator": "equalTo" }""", "property 'operator' does not apply to type 'list'")]
    [InlineData("""{ "type": "custom", "formula": "A1>0", "min": 1 }""", "property 'min' does not apply to type 'custom'")]
    [InlineData("""{ "type": "list", "values": ["A"], "message": "x" }""", "unknown property 'message'")]
    public void PropertyNotFittingTheType_IsError(string ruleJson, string expected)
        => SingleError(OneRule(ruleJson)).Should().Contain(expected);

    // ── Bounds ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{ "type": "wholeNumber", "operator": "equalTo", "min": 1.5 }""", "'min' of type 'wholeNumber' needs a whole JSON number, got number 1.5.")]
    [InlineData("""{ "type": "wholeNumber", "operator": "equalTo", "min": "1" }""", "'min' of type 'wholeNumber' needs a whole JSON number, got string \"1\".")]
    [InlineData("""{ "type": "decimal", "operator": "equalTo", "min": true }""", "'min' of type 'decimal' needs a JSON number, got true.")]
    [InlineData("""{ "type": "textLength", "operator": "lessThan", "min": -1 }""", "'min' of type 'textLength' must not be negative, got -1.")]
    [InlineData("""{ "type": "date", "operator": "greaterThan", "min": "31.12.2025" }""", "'min' of type 'date' needs a date in yyyy-MM-dd form, got string \"31.12.2025\".")]
    [InlineData("""{ "type": "date", "operator": "greaterThan", "min": 45658 }""", "'min' of type 'date' needs a date in yyyy-MM-dd form, got number 45658.")]
    [InlineData("""{ "type": "time", "operator": "lessThan", "min": "25:00" }""", "'min' of type 'time' needs a time in HH:mm or HH:mm:ss form, got string \"25:00\".")]
    [InlineData("""{ "type": "decimal", "operator": "between", "min": 1 }""", "property 'max' is missing; operator 'between' needs 'min' and 'max'.")]
    [InlineData("""{ "type": "decimal", "operator": "greaterThan", "min": 1, "max": 2 }""", "'max' applies only to operator 'between' or 'notBetween', not 'greaterThan'.")]
    [InlineData("""{ "type": "decimal", "operator": "greaterThan" }""", "property 'min' is missing.")]
    [InlineData("""{ "type": "wholeNumber", "operator": "between", "min": 10, "max": 1 }""", "'min' (10) is greater than 'max' (1).")]
    [InlineData("""{ "type": "date", "operator": "between", "min": "2025-12-31", "max": "2025-01-01" }""", "'min' (2025-12-31) is greater than 'max' (2025-01-01).")]
    public void Bound_Invalid_IsError(string ruleJson, string expected)
        => SingleError(OneRule(ruleJson)).Should().Be($"sheets[0] 'RLE' rules[0] (G2): {expected}");

    // ── Lists ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{ "type": "list" }""", "type 'list' needs 'values' (an array of strings) or 'source'")]
    [InlineData("""{ "type": "list", "values": ["A"], "source": "X!A1:A2" }""", "type 'list' takes 'values' or 'source', not both.")]
    [InlineData("""{ "type": "list", "values": [] }""", "'values' must be a non-empty array of strings, got an empty array.")]
    [InlineData("""{ "type": "list", "values": "Yes,No" }""", "'values' must be a non-empty array of strings, got string")]
    [InlineData("""{ "type": "list", "values": ["Yes", 1] }""", "values[1] must be a non-empty string, got number 1.")]
    [InlineData("""{ "type": "list", "values": ["Yes", " "] }""", "values[1] must be a non-empty string")]
    [InlineData("""{ "type": "list", "values": ["Yes, really"] }""", "values[0] 'Yes, really' must not contain a comma")]
    [InlineData("""{ "type": "list", "values": ["Say \"hi\""] }""", "must not contain a comma, a double quote")]
    [InlineData("""{ "type": "list", "values": ["Yes", "No", "Yes"] }""", "values[2] 'Yes' repeats values[0].")]
    [InlineData("""{ "type": "list", "source": "Yes,No" }""", "'source' 'Yes,No' is not a range or defined name; write an inline list as 'values'.")]
    [InlineData("""{ "type": "list", "source": "Yes (partly),No" }""", "'source' 'Yes (partly),No' is not a range or defined name. Write an inline list as 'values'")]
    [InlineData("""{ "type": "list", "source": "OFFSET(MyList,0,0,3,1)" }""", "is not a range or defined name.")]
    [InlineData("""{ "type": "list", "source": "OFFSET(Lists!$A$1,0,0,3,1)" }""", "is not a range or defined name.")]
    [InlineData("""{ "type": "list", "source": "" }""", "'source' must be a non-empty string")]
    public void List_Invalid_IsError(string ruleJson, string expected)
        => SingleError(OneRule(ruleJson)).Should().Contain(expected);

    [Fact]
    public void List_InlineLongerThan255Characters_IsError()
    {
        var values = string.Join(", ", Enumerable.Range(0, 30).Select(i => $"\"Item number {i:00}\""));   // 30 × 14 + 29 commas
        SingleError(OneRule($$"""{ "type": "list", "values": [ {{values}} ] }""")).Should().Contain(
            "the inline list is 449 characters long; Excel allows at most 255.");
    }

    [Fact]
    public void List_Exactly255Characters_IsAccepted()
    {
        var item = new string('x', 255);
        SingleItem(OneRule($$"""{ "type": "list", "values": [ "{{item}}" ] }""")).Rule!.Formula.Should().Be($"\"{item}\"");
    }

    [Fact]
    public void Custom_WithoutFormula_IsError()
        => SingleError(OneRule("""{ "type": "custom" }""")).Should().Contain("type 'custom' needs 'formula'");

    [Fact]
    public void Custom_BlankFormula_IsError()
        => SingleError(OneRule("""{ "type": "custom", "formula": "=" }""")).Should().Contain("'formula' must be a non-empty string");

    // ── Items and addresses ───────────────────────────────────────────────────

    [Theory]
    [InlineData("XFD1048576")]
    [InlineData("A1:XFD6")]
    public void Address_WithinLimits_IsAccepted(string address)
        => SingleItem(OneRule("null", address)).Address.Should().Be(address);

    [Theory]
    [InlineData("XFE1", "'XFE1' is outside the worksheet (A1 to XFD1048576).")]
    [InlineData("A0:A5", "'A0:A5' is outside the worksheet (A1 to XFD1048576).")]
    [InlineData("G2:G", "'G2:G' is not a cell or range address such as \"G2\" or \"G2:G40\".")]
    [InlineData("G:G", "'G:G' is not a cell or range address")]
    [InlineData("$G$2", "'$G$2' is not a cell or range address")]
    [InlineData("A1:B2:C3", "'A1:B2:C3' is not a cell or range address")]
    public void Address_Invalid_IsError(string address, string expected)
        => SingleError(OneRule("null", address)).Should().StartWith($"sheets[0] 'RLE' rules[0]: {expected}");

    [Fact]
    public void Range_OverTheCellCap_IsError()
        => SingleError(OneRule("null", "A1:J10001")).Should().Be(
            "sheets[0] 'RLE' rules[0] (A1:J10001): the range has 100010 cells; at most 100000 are allowed per rule.");

    [Fact]
    public void Range_AtTheCellCap_IsAccepted()
        => SingleItem(OneRule("null", "A1:J10000")).Range.CellCount.Should().Be(100_000);

    [Fact]
    public void OverlappingItems_OnOneSheet_AreAnError()
        => SingleError("""
            { "sheets": [ { "sheetName": "RLE", "rules": [
                { "address": "G2:G40", "rule": null },
                { "address": "F10:H10", "rule": null } ] } ] }
            """).Should().Be(
                "sheets[0] 'RLE' rules[1] (F10:H10): overlaps rules[0] (G2:G40); each cell may be named by one rule only.");

    [Fact]
    public void SameRange_OnTwoSheets_IsAllowed()
        => StaticValidationRuleFileParser.Parse("""
            { "sheets": [
                { "sheetName": "A", "rules": [ { "address": "G2:G40", "rule": null } ] },
                { "sheetName": "B", "rules": [ { "address": "G2:G40", "rule": null } ] } ] }
            """).Errors.Should().BeEmpty();

    [Theory]
    [InlineData("""{ "address": "G2" }""", "sheets[0] 'RLE' rules[0] (G2): property 'rule' is missing (use \"rule\": null to remove a rule).")]
    [InlineData("""{ "rule": null }""", "sheets[0] 'RLE' rules[0]: property 'address' is missing.")]
    [InlineData("""{ "address": 2, "rule": null }""", "sheets[0] 'RLE' rules[0]: 'address' must be a string such as \"G2\" or \"G2:G40\", got number 2.")]
    [InlineData("""{ "address": "G2", "rule": "list" }""", "sheets[0] 'RLE' rules[0] (G2): 'rule' must be an object, or null to remove the rule; got string \"list\".")]
    [InlineData("""{ "address": "G2", "rule": null, "value": 1 }""", "sheets[0] 'RLE' rules[0] (G2): unknown property 'value'; allowed: address, rule, comment.")]
    [InlineData("""{ "address": "G2", "rule": null, "comment": 1 }""", "sheets[0] 'RLE' rules[0] (G2): 'comment' must be a string, got number 1.")]
    [InlineData("\"G2\"", "sheets[0] 'RLE' rules[0]: must be an object with 'address' and 'rule', got string \"G2\".")]
    public void Item_Malformed_IsError(string itemJson, string expected)
        => SingleError(OneItem(itemJson)).Should().Be(expected);

    // ── Sheets and root ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{ "rules": [ { "address": "G2", "rule": null } ] }""", "sheets[0]: property 'sheetName' is missing.")]
    [InlineData("""{ "sheetName": " ", "rules": [ { "address": "G2", "rule": null } ] }""", "sheets[0]: 'sheetName' is blank.")]
    [InlineData("""{ "sheetName": "RLE" }""", "sheets[0] 'RLE': property 'rules' is missing.")]
    [InlineData("""{ "sheetName": "RLE", "rules": [] }""", "sheets[0] 'RLE': 'rules' is empty; list at least one rule.")]
    [InlineData("""{ "sheetName": "RLE", "rules": {} }""", "sheets[0] 'RLE': 'rules' must be an array, got an object.")]
    [InlineData("""{ "sheetName": "RLE", "entries": [], "rules": [ { "address": "G2", "rule": null } ] }""", "sheets[0] 'RLE': unknown property 'entries'; allowed: sheetName, rules, comment.")]
    public void Sheet_Malformed_IsError(string sheetJson, string expected)
        => SingleError($$"""{ "sheets": [ {{sheetJson}} ] }""").Should().Be(expected);

    [Fact]
    public void SheetName_DuplicateCaseInsensitive_IsError()
        => SingleError("""
            { "sheets": [
                { "sheetName": "RLE", "rules": [ { "address": "G2", "rule": null } ] },
                { "sheetName": "rle", "rules": [ { "address": "G3", "rule": null } ] } ] }
            """).Should().Be("sheets[1]: sheet 'rle' is already named in sheets[0]; list each sheet once.");

    [Theory]
    [InlineData("{}", "rules file: property 'sheets' is missing.")]
    [InlineData("""{ "sheets": [] }""", "rules file: 'sheets' is empty; name at least one sheet.")]
    [InlineData("""{ "sheets": 1 }""", "rules file: 'sheets' must be an array, got number 1.")]
    [InlineData("[]", "The rules file must be a JSON object with a 'sheets' array, got an array.")]
    public void Root_Malformed_IsError(string json, string expected)
        => SingleError(json).Should().Be(expected);

    [Fact]
    public void Json_Invalid_IsError()
        => SingleError("{ \"sheets\": [").Should().StartWith("The rules file is not valid JSON:");

    [Fact]
    public void AllErrors_AreCollectedInOneResult()
    {
        var errors = ErrorsOf("""
            { "sheets": [ { "sheetName": "RLE", "rules": [
                { "address": "G2:G3", "rule": { "type": "anyValue" } },
                { "address": "G3", "rule": null },
                { "address": "H2", "rule": { "type": "decimal", "operator": "between", "min": "x" } } ] } ] }
            """);
        errors.Should().HaveCount(4);
        errors.Should().Contain(e => e.StartsWith("sheets[0] 'RLE' rules[0] (G2:G3): unknown type 'anyValue'"));
        errors.Should().Contain(e => e.StartsWith("sheets[0] 'RLE' rules[1] (G3): overlaps rules[0]"));
        errors.Should().Contain(e => e.StartsWith("sheets[0] 'RLE' rules[2] (H2): 'min' of type 'decimal'"));
        errors.Should().Contain(e => e.StartsWith("sheets[0] 'RLE' rules[2] (H2): property 'max' is missing"));
    }
}
