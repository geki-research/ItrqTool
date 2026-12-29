using System.IO;
using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Integration.Tests.ValidationTasks;
using ItrqTool.Presentation;
using ItrqTool.Tasks.WorksheetStructure;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests;

/// <summary>Every kind of JSON file a task reads is refused when it is saved in the Windows code page.</summary>
public sealed class JsonEncodingTests
{
    private const string Refused = "is not saved as UTF-8. Save it as UTF-8 and try again.";

    // Valid in every parser up to the "ü": the encoding is checked first.
    private static string BadFile(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, """{ "x": "Prüfung" }""", Encoding.Latin1);
        return path;
    }

    public static TheoryData<string, string, string> TaskFiles => new()
    {
        // task, parameter with the bad file, inputs that must exist
        { "StaticValueInject", "valuesFullFilename", "targetTemplate" },
        { "StaticValidationRuleInject", "validationRulesFullFilename", "targetTemplate" },
        { "FeedbackChecklistAssembler", "configurationFullFilename", "findings" },
        { "ControlLevelQuestionDiff", "previousConfigurationFullFilename", "" },
        { "ControlLevelQuestionDiff", "currentConfigurationFullFilename", "" },
        { "GeneralDataDiff", "currentConfigurationFullFilename", "" },
        { "RiskLevelQuestionDiff", "currentConfigurationFullFilename", "" },
        { "GeneralDataIdentityCheck", "currentStructureFullFilename", "currentTemplate,previousTemplate" },
        { "RiskLevelExposureValidation_v01", "currentStructureFullFilename", "currentResponse,emptyTemplate,previousResponse" },
        { "GrossCostsLossesValidation_v02", "structureFullFilename", "currentResponse,emptyTemplate" },
        { "ControlLevelQuestionInject_v02_to_v01", "configurationFullFilename", "previousResponse,currentTemplate" },
    };

    [Theory]
    [MemberData(nameof(TaskFiles))]
    public Task Task_NamesTheFile(string taskType, string parameter, string inputNames) => InTempDir(async dir =>
    {
        var book = Path.Combine(dir, "book.xlsx");
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("Q"); wb.SaveAs(book); }
        var layout = Path.Combine(dir, "layout.json");
        await File.WriteAllTextAsync(layout, """{ "sheetName": "Q" }""");
        // The tasks refuse parameters they do not know.
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (taskType.EndsWith("Diff"))
        {
            parameters["previousWorkbookFullFilename"] = parameters["currentWorkbookFullFilename"] = book;
            parameters["previousConfigurationFullFilename"] = parameters["currentConfigurationFullFilename"] = layout;
        }
        else if (parameter == "currentStructureFullFilename")
            parameters["previousStructureFullFilename"] = layout;
        parameters[parameter] = BadFile(dir, "bad.json");

        var services = new ServiceCollection();
        services.AddItrqToolServices(Path.Combine(dir, "wf"), Path.Combine(dir, "work"));
        using var provider = services.BuildServiceProvider();
        var task = provider.GetRequiredService<ITaskRegistry>().FindTask(taskType);
        task.Should().NotBeNull();
        var result = await task!.ExecuteAsync(new TaskExecutionContext("t",
            inputNames.Split(',', StringSplitOptions.RemoveEmptyEntries).ToDictionary(n => n, _ => book),
            new Dictionary<string, string>
            {
                ["output"] = Path.Combine(dir, "o.xlsx"), ["checklist"] = Path.Combine(dir, "c.xlsx"), ["report"] = Path.Combine(dir, "r"),
            }, NullLogger.Instance, dir) { Parameters = parameters }, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error && m.Text.Contains("bad.json'") && m.Text.Contains(Refused),
            string.Join(" | ", result.Messages.Select(m => m.Text)));
        return 0;
    });

    [Theory]
    [InlineData("currentStructureFullFilename")]
    [InlineData("previousStructureFullFilename")]
    [InlineData("allowedEmptyAnswersFullFilename")]
    [InlineData("consistencyRulesFullFilename")]
    public Task QuestionnaireValidation_NamesTheFile(string parameter) => InTempDir(async dir =>
    {
        foreach (var run in new Func<Action<Dictionary<string, string>>, Task>[]
                 { p => Rlq(V01, parameters: p), p => Gd(V02PrevV01, parameters: p) })
        {
            var probe = TaskProbe.Start(_ => { });
            // The fixture itself fails the test when the task does not succeed; here that is what we want.
            await FluentActions.Awaiting(() => run(p => p[parameter] = BadFile(dir, "bad.json"))).Should().ThrowAsync<Exception>();
            probe.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
                .Which.Text.Should().Contain("bad.json' " + Refused);
        }
        return 0;
    });

    [Fact]
    public Task HeaderSchema_IsAnAssetErrorNamingTheFile() => InTempDir(dir =>
    {
        Directory.CreateDirectory(Path.Combine(dir, "schemas"));
        BadFile(Path.Combine(dir, "schemas"), "clq-v01.structure.json");

        FluentActions.Invoking(() => new WorksheetStructureSchemaLoader().Load(new WorksheetSchemaRef("clq", "v01"), dir))
            .Should().Throw<WorksheetSchemaLoadException>().Which.Message.Should().Contain(Refused);
        return Task.FromResult(0);
    });

    [Fact]
    public Task Umlauts_ArriveInTheWorkbook() => InTempDir(async dir =>
    {
        var template = Path.Combine(dir, "t.xlsx");
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("S").Cell("A1").Value = "x"; wb.SaveAs(template); }
        const string json = """{ "sheets": [ { "sheetName": "S", "entries": [ { "address": "G2", "type": "text", "value": "Prüfung" } ] } ] }""";
        foreach (var encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode })
        {
            var (values, output) = (Path.Combine(dir, "v.json"), Path.Combine(dir, $"o{encoding.CodePage}{encoding.Preamble.Length}.xlsx"));
            await File.WriteAllTextAsync(values, json, encoding);
            var task = new Tasks.StaticValueInjectTask(Reader(), new Infrastructure.Excel.ClosedXmlTemplateWriter(),
                NullLogger<Tasks.StaticValueInjectTask>.Instance);
            var result = await task.ExecuteAsync(new TaskExecutionContext("i",
                new Dictionary<string, string> { ["targetTemplate"] = template },
                new Dictionary<string, string> { ["output"] = output }, NullLogger.Instance, dir)
            { Parameters = new Dictionary<string, string> { ["valuesFullFilename"] = values } }, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            using var wb = new XLWorkbook(output);
            wb.Worksheet("S").Cell("G2").GetString().Should().Be("Prüfung");
        }
        return 0;
    });
}
