using System.IO;
using FluentAssertions;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure.Excel;
using ItrqTool.Integration.Tests.ClqV0xCrossVersion;
using ItrqTool.Integration.Tests.GclV01;
using ItrqTool.Integration.Tests.GclV02;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireStructure;
using Xunit;
using static ItrqTool.Integration.Tests.IdentityCheck.IdentityTemplateFixture;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// A cell with two data-validation rules inside the configured sections gives one warning in the task's messages, never a
/// finding (user decision 2026-12-28); outside the sections it is not of interest.
/// </summary>
public sealed class OverlappingRuleWarningTests
{
    private static async Task<(TaskProbe Probe, ValidationReport Report)> Validate(string stack, params (string Input, string Range)[] rules)
    {
        var probe = TaskProbe.Start(inputs =>
        {
            foreach (var (input, range) in rules)
            {
                var sheet = TaskProbe.FirstSheet(inputs[input]);
                // Two of its own first, so that the cell has two rules whatever the fixture put there.
                TaskProbe.AddRule(inputs[input], sheet, range, "first,1");
                TaskProbe.AddRule(inputs[input], sheet, range, "second,2");
            }
        });
        ValidationReport? report = null;
        switch (stack.Split(' '))
        {
            case ["rlq", var v]: report = await Rlq(v); break;
            case ["gd", var v]:  report = await Gd(v); break;
            case ["clq", var v]: await ClqCrossVersionFixture.With(v, async f => report = await f.Run()); break;
            case ["gcl01"]: report = await Gcl01(); break;
            case ["gcl02"]: report = await Gcl02(); break;
            case ["isa"]:   report = await Isa(); break;
            default:        report = await Rle(); break;
        }
        return (probe, report!);
    }

    private static string AnswerCell(string version, int row) => $"{ClqCrossVersionFixture.Structure(version).Columns!.Answer!.Column}{row}";

    [Theory]
    [InlineData("rlq " + V01, "L6")]
    [InlineData("rlq " + V02, "L6")]
    [InlineData("rlq " + V02PrevV01, "L6")]
    [InlineData("gd " + V01, "L11")]
    [InlineData("gd " + V02PrevV01, "L11")]
    [InlineData("clq v01", null)]
    [InlineData("clq v02", null)]
    // Other columns than the answer, also blank cells and columns the structure file doesn't name.
    [InlineData("clq v01", "F6")]
    [InlineData("clq v02", "Z6")]
    [InlineData("rlq " + V01, "G6")]
    [InlineData("rlq " + V02, "Z6")]
    [InlineData("rlq " + V02PrevV01, "Z6")]
    [InlineData("gd " + V01, "G11")]
    [InlineData("gd " + V02PrevV01, "Z11")]
    [InlineData("gcl01", "C5")]
    [InlineData("gcl02", "C5")]
    [InlineData("rle", "G4")]
    [InlineData("isa", "C4")]
    public async Task Validation_OneWarningNamingFileSheetCellAndBothRules_NoFindingAboutIt(string stack, string? cell)
    {
        cell ??= AnswerCell(stack[4..], ClqCrossVersionFixture.Structure(stack[4..]).Sections![0]!.FirstDataRow!.Value);

        var (probe, report) = await Validate(stack, ("emptyTemplate", cell), ("currentResponse", cell));

        foreach (var file in new[] { "current", "template" })
        {
            // A fixture with a rule of its own on the cell has three; the enforced one is then the fixture's.
            var own = probe.Warnings.Where(w => w.Split(',')[0].Contains(file) && w.Contains("two data-validation rules")).ToList();
            own.Should().NotBeEmpty(string.Join(" | ", probe.Messages.Select(m => m.Text)));
            own.Should().OnlyContain(w => w.Contains($"!{cell}:") && w.Contains("Excel enforces the first:") && w.Contains(" | "));
            own.Should().OnlyHaveUniqueItems();
        }
        report.Findings.Should().NotContain(f => f.CheckResult.Contains("two data-validation rules"));
    }

    [Theory]
    [InlineData("rlq " + V01, "L11")]
    [InlineData("rlq " + V02, "L11:L12")]
    [InlineData("gd " + V01, "L10")]
    [InlineData("gd " + V02PrevV01, "L10")]
    [InlineData("gcl02", "C2000")]
    [InlineData("isa", "C2000")]
    [InlineData("rle", "G2000")]
    public async Task Validation_OutsideTheSections_NoWarning(string stack, string range)
    {
        var (probe, _) = await Validate(stack, ("emptyTemplate", range), ("currentResponse", range));

        probe.Warnings.Should().NotContain(w => w.Contains("two data-validation rules"));
    }

    [Fact]
    public async Task Validation_WithoutDoubleRules_NoWarning()
    {
        var (probe, report) = await Validate("rlq " + V01);

        probe.Messages.Should().NotBeEmpty();
        probe.Warnings.Should().BeEmpty();
        report.Findings.Should().BeEmpty();
    }

    // The real case: C5 of "Gross costs and losses" (gitignored templates, must be present in templates/).
    [Theory]
    [InlineData("ITRQ_RefYear2025_CustomFormat_Template.xlsx", "v01")]
    [InlineData("ITRQ_RefYear2025H2-2026H1_CustomFormat_Template.xlsx", "v02")]
    public Task AuditorTemplate_AfterAnInject_C5HasNoFalseError_AndOneWarningIsAboutTheTemplate(string file, string version) => InTempDir(async dir =>
    {
        const string sheet = "Gross costs and losses";
        var template = Path.Combine(SolutionRoot(), "templates", file);
        File.Exists(template).Should().BeTrue($"the auditor template must be present (gitignored): {template}");
        var current = Path.Combine(dir, "current.xlsx");
        new ClosedXmlTemplateWriter().Populate(template, sheet, [new CellWriteEntry(5, "C", "Jan-Dec")], current);

        var probe = TaskProbe.Start(_ => { });
        var report = version == "v01"
            ? await GclV01Fixture.Run(dir, current, template)
            : await GclV02Fixture.Run(dir, current, template);

        report.Findings.Should().NotContain(f => f.CellAddresses.Contains("C5"), Dump(report.Findings));
        probe.Warnings.Should().ContainSingle(w => w.Contains("two data-validation rules"))
            .Which.Should().StartWith($"{file}, '{sheet}'!C5: ").And.Contain("Auf-Jul").And.Contain("Aug-Jul");
        return 0;
    });

    [Fact]
    public Task AuditorTemplate_InAChainOfInjects_OnlyTheFirstWarns() => InTempDir(async dir =>
    {
        var file = Path.Combine(SolutionRoot(), "templates", "ITRQ_RefYear2025H2-2026H1_CustomFormat_Template.xlsx");
        var values = Path.Combine(dir, "v.json");
        await File.WriteAllTextAsync(values, """
            { "sheets": [ { "sheetName": "Gross costs and losses", "entries": [ { "address": "C5", "type": "text", "value": "Jan-Dec" } ] } ] }
            """);
        async Task<List<string>> Inject(string template, string output)
        {
            var task = new ItrqTool.Tasks.StaticValueInjectTask(Reader(), new ClosedXmlTemplateWriter(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ItrqTool.Tasks.StaticValueInjectTask>.Instance);
            var result = await task.ExecuteAsync(new TaskExecutionContext("i",
                new Dictionary<string, string> { ["targetTemplate"] = template },
                new Dictionary<string, string> { ["output"] = output },
                Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, dir)
            { Parameters = new Dictionary<string, string> { ["valuesFullFilename"] = values } }, CancellationToken.None);
            result.Succeeded.Should().BeTrue();
            result.Messages.Should().Contain(m => m.Text.StartsWith("Injected 1 cell(s)"));
            return result.Messages.Where(m => m.Severity != MessageSeverity.Info).Select(m => m.Text).ToList();
        }
        var (one, two) = (Path.Combine(dir, "1.xlsx"), Path.Combine(dir, "2.xlsx"));

        (await Inject(file, one)).Should().ContainSingle().Which.Should()
            .StartWith("ITRQ_RefYear2025H2-2026H1_CustomFormat_Template.xlsx, 'Gross costs and losses'!C5: ")
            .And.EndWith("The output keeps only the enforced rule.");
        (await Inject(one, two)).Should().BeEmpty();
        return 0;
    });

    [Theory]
    [InlineData("ControlLevelQuestionIdentityCheck", "clq-v01.json")]
    [InlineData("RiskLevelQuestionIdentityCheck", "rlq-v02.json")]
    [InlineData("GeneralDataIdentityCheck", "gd-v01.json")]
    public Task IdentityCheck_WarnsAboutBlankAnswerCells_InsideTheSectionsOnly(string taskType, string structureFile) => InTempDir(async dir =>
    {
        var (current, previous) = (Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "previous.xlsx"));
        int first;
        foreach (var path in new[] { current, previous })
            switch (structureFile[..3])
            {
                case "clq": var c = ClqStructureLoader.Load(StructureJson(structureFile)); WriteClq(path, c, ClqQuestions(c)); break;
                case "rlq": var r = RlqStructureLoader.Load(StructureJson(structureFile)); WriteRlq(path, r, RlqQuestions(r)); break;
                default:    var g = GdStructureLoader.Load(StructureJson(structureFile), "v01"); WriteGd(path, g, GdQuestions(g)); break;
            }
        first = structureFile[..3] switch
        {
            "clq" => ClqStructureLoader.Load(StructureJson(structureFile)).Sections![0]!.FirstDataRow!.Value,
            "rlq" => RlqStructureLoader.Load(StructureJson(structureFile)).Sections![0]!.FirstDataRow!.Value,
            _     => GdStructureLoader.Load(StructureJson(structureFile), "v01").Sections![0].FirstDataRow,
        };
        using (var wb = new ClosedXML.Excel.XLWorkbook(current))
        {
            wb.Worksheets.First().Range($"S{first}:S{first + 1}").Merge();
            wb.Save();
        }
        foreach (var range in new[] { $"T{first}", "T3000", "U1:U1048576", $"S{first}:S{first + 1}" })
        {
            var sheet = TaskProbe.FirstSheet(current);
            TaskProbe.AddRule(current, sheet, range, "first,1");
            TaskProbe.AddRule(current, sheet, range, "second,2");
        }

        var outcome = await RunAsync(taskType, current, previous, structureFile, structureFile, dir);

        outcome.Result.Succeeded.Should().BeTrue(string.Join(" | ", outcome.Result.Messages.Select(m => m.Text)));
        // One rule pair, so one warning: the cell in T, column U only inside the sections, S without the hidden cell.
        outcome.Result.Messages.Where(m => m.Text.Contains("two data-validation rules")).Should().ContainSingle()
            .Which.Should().Match<TaskMessage>(m => m.Severity == MessageSeverity.Warning
                && m.Text.StartsWith("current.xlsx, ") && m.Text.Contains($"!S{first}, T{first}, U{first}:U") && !m.Text.Contains("U1:")
                && !m.Text.Contains("3000") && !m.Text.Contains("1048576")
                && m.Text.Contains("first: List: first | 1") && m.Text.Contains("second: List: second | 2"));
        return 0;
    });
}
