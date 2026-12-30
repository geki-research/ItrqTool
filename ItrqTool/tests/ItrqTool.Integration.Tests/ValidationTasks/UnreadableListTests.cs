using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure.Excel;
using ItrqTool.Integration.Tests.GclV02;
using ItrqTool.Tasks;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// A dropdown whose list cannot be read does not end the task (user decision 2026-12-28): a check that needs the
/// list reports it, and a list no check uses has no effect. Deleting the sheet behind a dropdown makes Excel
/// rewrite its source to <c>#REF!</c>.
/// </summary>
public sealed class UnreadableListTests
{
    private const string Unresolvable = "could not be resolved from the empty template";

    private static Action<IXLWorksheet> List(string cell, string source) =>
        ws => ws.Cell(cell).CreateDataValidation().List(source);

    // Unreadable in the response only: the list differs from the template's, which is the finding.
    [Theory]
    [InlineData("#REF!")]
    [InlineData("#REF!$A$1:$A$3")]
    [InlineData("Lists!$A$1:$A$3")]
    [InlineData("[1]Lists!$A$1:$A$3")]
    [InlineData("OFFSET(Lists!$A$1,0,0,3,1)")]
    [InlineData("INDIRECT($A$1)")]
    [InlineData("NoSuchName")]
    public async Task Rlq_InTheResponse_IsAChangedRule(string source)
    {
        var report = await Rlq(V01, current: List("L6", source));

        report.Findings.Should().ContainSingle(Dump(report.Findings))
            .Which.Should().Match<ValidationFinding>(f =>
                f.Check == ValidationCheck.FrozenConstraint && f.CellAddresses == "L6");
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    [InlineData(V02PrevV01)]
    public async Task Rlq_InTheTemplate_IsReportedAsUnresolvable(string version)
    {
        var report = await Rlq(version, template: List("L6", "#REF!$A$1:$A$3"), current: List("L6", "#REF!$A$1:$A$3"));

        report.Findings.Should().Contain(f => f.CellAddresses == "L6" && f.CheckResult.Contains(Unresolvable),
            Dump(report.Findings));
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02PrevV01)]
    public async Task Gd_InTheResponse_IsReported(string version)
    {
        var report = await Gd(version, current: List("L11", "#REF!$A$2:$A$16"));

        report.Findings.Select(f => (f.Check, f.CellAddresses)).Should().BeEquivalentTo(new[] { (ValidationCheck.FrozenConstraint, "L11"), (ValidationCheck.InputConformance, "L11") }, Dump(report.Findings));
    }

    [Theory]
    [InlineData("rlq " + V01)]
    [InlineData("rlq " + V02)]
    [InlineData("rlq " + V02PrevV01)]
    [InlineData("gd " + V01)]
    [InlineData("gd " + V02PrevV01)]
    [InlineData("rle")]
    [InlineData("isa")]
    public async Task InThePreviousResponse_HasNoEffect(string stack)
    {
        const string broken = "#REF!$A$1:$A$4";
        var report = stack.Split(' ') switch
        {
            ["rlq", var v] => await Rlq(v, previous: List("L6", broken)),
            ["gd", var v]  => await Gd(v, previous: List("L11", broken)),
            ["rle"]        => await Rle(previous: List("G4", broken)),
            _              => await Isa(previous: List("C4", broken)),
        };

        report.Findings.Should().BeEmpty(Dump(report.Findings));
    }

    [Fact]
    public async Task InAColumnWithoutAListCheck_HasNoEffect()
    {
        (await Gcl02(current: List("H10", "=INDIRECT($H$9)"))).Findings.Should().BeEmpty();
        (await Isa(current: List("E4", "=INDIRECT($E$3)"))).Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Rle_InTheTemplate_IsReportedAsUnresolvable()
    {
        var broken = List("G4", "#REF!$A$1:$A$4");
        var report = await Rle(current: broken, template: broken);

        report.Findings.Should().ContainSingle(Dump(report.Findings))
            .Which.CheckResult.Should().Contain(Unresolvable);
    }

    // The injects share the resolver: the cell is skipped with a Warning, the others are written.
    [Theory]
    [InlineData("NoSuchName")]
    [InlineData("#REF!$A$2:$A$16")]
    public Task StaticValueInject_SkipsTheCellAndWritesTheOthers(string source) => InTempDir(async dir =>
    {
        var (template, values, filled) = (Path.Combine(dir, "t.xlsx"), Path.Combine(dir, "v.json"), Path.Combine(dir, "o.xlsx"));
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("S");
            ws.Cell("A1").Value = "x";
            ws.Cell("G2").CreateDataValidation().List(source);
            wb.SaveAs(template);
        }
        await File.WriteAllTextAsync(values, """
            { "sheets": [ { "sheetName": "S", "entries": [
              { "address": "G2", "type": "text", "value": "a" },
              { "address": "G3", "type": "text", "value": "b" } ] } ] }
            """);
        var task = new StaticValueInjectTask(Reader(), new ClosedXmlTemplateWriter(), NullLogger<StaticValueInjectTask>.Instance);
        var result = await task.ExecuteAsync(new TaskExecutionContext("i",
            new Dictionary<string, string> { ["targetTemplate"] = template },
            new Dictionary<string, string> { ["output"] = filled }, NullLogger.Instance, dir)
        { Parameters = new Dictionary<string, string> { ["valuesFullFilename"] = values } }, CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Warning && m.Text.Contains("could not be resolved"));
        using var output = new XLWorkbook(filled);
        output.Worksheet("S").Cell("G2").IsEmpty().Should().BeTrue();
        output.Worksheet("S").Cell("G3").GetString().Should().Be("b");
        return 0;
    });

    private sealed class CountingReader(IExcelStructureReader inner) : IExcelStructureReader
    {
        public int WorkbookReads { get; private set; }

        public IReadOnlyList<ExcelRowStructure> ReadRows(string filePath, string sheetName)
        { WorkbookReads++; return inner.ReadRows(filePath, sheetName); }

        public IReadOnlyDictionary<string, ExcelCellStructure> ReadCells(string filePath, string sheetName, IReadOnlyList<string> a1Ranges)
        { WorkbookReads++; return inner.ReadCells(filePath, sheetName, a1Ranges); }

        public IReadOnlyList<string>? ResolveDefinedNameValues(string filePath, string sheetName, string name)
        { WorkbookReads++; return inner.ResolveDefinedNameValues(filePath, sheetName, name); }

        public IReadOnlyList<string> GetWorksheetNames(string filePath)
        { WorkbookReads++; return inner.GetWorksheetNames(filePath); }
    }

    // Each read opens the workbook; the production table has 1081 rows (about 5 minutes when read per row).
    [Theory]
    [InlineData("submissionDate", 2)]   // submission date: one read for the table, one for the list
    [InlineData("submittingEntityCode", 1)]   // submitting entity: no check uses its list
    public async Task ADropdownFilledDownATable_IsReadOnce(string role, int expectedReads)
    {
        var json = GclV02Fixture.EditedStructureJson(root => root["table"]!["lastRow"] = 49);
        var column = System.Text.Json.Nodes.JsonNode.Parse(json)!["table"]!["columns"]![role]!["column"]!.GetValue<string>();
        var reads = await InTempDir(dir =>
        {
            var path = Path.Combine(dir, "current.xlsx");
            GclV02Fixture.Write(path, GclV02Fixture.Kind.Current, json, ws =>
            {
                var lists = ws.Workbook.Worksheets.Add("Lists");
                lists.Cell("A1").Value = "one";
                lists.Cell("A2").Value = "two";
                ws.Range($"{column}10:{column}49").CreateDataValidation().List("Lists!$A$1:$A$2");
            });
            var reader = new CountingReader(Reader());
            GclReader.Read(reader, path, GclStructureLoader.Load(json, "v02"), scanBelowTable: false);
            return Task.FromResult(reader.WorkbookReads);
        });

        reads.Should().Be(expectedReads);
    }

    // A workbook that can no longer be opened is not an unreadable list: it still ends the task.
    [Theory]
    [InlineData(true, "Lists!$A$1:$A$2")]
    [InlineData(true, "SomeName")]
    [InlineData(false, "Lists!$A$1:$A$2")]
    [InlineData(false, "SomeName")]
    public Task LockedOrMissingWorkbook_StillFails(bool exists, string source) => InTempDir<object?>(dir =>
    {
        var path = Path.Combine(dir, "response.xlsx");
        if (exists)
        {
            using var wb = new XLWorkbook();
            wb.AddWorksheet("Lists").Cell("A1").Value = "Yes";
            wb.SaveAs(path);
        }
        using var locked = exists ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None) : null;

        var resolve = () => DvRangeRefResolver.Resolve(
            Reader(), path, "Sheet", ["a question"], _ => "List", _ => source, _ => null, (q, _) => q);

        resolve.Should().Throw<Exception>();
        return Task.FromResult<object?>(null);
    });

    // The check reads the response's own list, so the message names the response, not the intact template.
    [Theory]
    [InlineData(V01)]
    [InlineData(V02PrevV01)]
    public async Task Gd_InTheResponse_TheMessageNamesTheResponse(string version)
    {
        var report = await Gd(version, current: List("L11", "=NoSuchName"));

        report.Findings.Should().ContainSingle(f => f.Check == ValidationCheck.InputConformance, Dump(report.Findings))
            .Which.CheckResult.Should().Contain("could not be resolved from the response").And.NotContain("template");
    }

    // A formula with commas is no list of values: its answers must not be called "not allowed".
    [Fact]
    public async Task AFormulaWithCommas_IsUnresolvable_NotAListOfValues()
    {
        var formula = List("L6", "OFFSET(MyList,0,0,3,1)");
        var report = await Rlq(V01, template: formula, current: formula);

        report.Findings.Should().ContainSingle(Dump(report.Findings))
            .Which.Should().Match<ValidationFinding>(f => f.CellAddresses == "L6" && f.CheckResult.Contains(Unresolvable));
    }

    // The items hold a "$" and a "!", which are no reference inside quotes.
    [Theory]
    [InlineData("Yes", true)]
    [InlineData("US$", true)]
    [InlineData("Other", false)]
    public async Task AListWithADollarSign_IsAListOfValues(string answer, bool allowed)
    {
        var list = List("L6", "\"Yes,No!,US$\"");
        var report = await Rlq(V01, template: list, current: ws => { list(ws); ws.Cell("L6").Value = answer; });

        report.Findings.Where(f => f.Check == ValidationCheck.InputConformance).Select(f => f.CellAddresses)
            .Should().Equal(allowed ? [] : ["L6"], Dump(report.Findings));
    }
}
