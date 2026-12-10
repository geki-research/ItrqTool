using ItrqTool.Domain;
using ItrqTool.Tasks.RiskLevelExposureValidation;

namespace ItrqTool.Tasks.Tests.RiskLevelExposureValidation;

/// <summary>Small in-memory RLE fixtures shared by the RLE unit tests.</summary>
internal static class RleTestData
{
    public static string Col(string role, string letter, string headerSuffix = "") => $$"""
      "{{role}}":{"column":"{{letter}}","header":"{{role}} header{{headerSuffix}}"}
    """;

    /// <summary>A valid structure file; every part can be replaced for a rejection test.</summary>
    public static string StructureJson(
        string version = "v01", string questionnaire = "rle", string? columns = null, string? domains = null,
        string headerSuffix = "", string sheetName = "IT Risk Level Assessment") => $$"""
    {
      "questionnaire":"{{questionnaire}}","version":"{{version}}","formatVersion":1,
      "sheetName":"{{sheetName}}","headerRow":2,
      "columns":{ {{columns ?? Columns(headerSuffix: headerSuffix)}} },
      "domains":[ {{domains ?? """{"row":3,"name":"IT security risk"},{"row":5,"name":"IT change risk"}"""}} ]
    }
    """;

    public static string Columns(string answer = "G", string headerSuffix = "") =>
        string.Join(",",
            Col("domain", "D", headerSuffix), Col("previousAnswer", "E"), Col("previousExplanation", "F"),
            Col("answer", answer), Col("explanation", "H"), Col("providedBy", "K"));

    public static RleStructure Structure(string? domains = null) =>
        RleStructureLoader.Load(StructureJson(domains: domains), "v01");

    public static ExcelCellStructure Text(string text) => new(text, null, null, null);

    public static ExcelCellStructure ListCell(string text, string formula = "\"1,2,3,4\"", object? native = null) =>
        new(text, "List", formula, null, NativeValue: native);

    public static RleQuestion Question(
        string domain, int row = 4, string? answer = "2", string? explanation = "why", string? providedBy = "Unit-A",
        IReadOnlyList<string>? listValues = null) => new()
    {
        RowNumber          = row,
        Domain             = domain,
        Answer             = answer,
        Explanation        = explanation,
        ProvidedBy         = providedBy,
        AnswerDvType       = "List",
        AnswerDvFormula    = "\"1,2,3,4\"",
        AnswerDvListValues = listValues ?? ["1", "2", "3", "4"],
    };
}
