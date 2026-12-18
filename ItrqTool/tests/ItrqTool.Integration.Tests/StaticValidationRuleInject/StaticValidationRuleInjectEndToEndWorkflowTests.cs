using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;
using ItrqTool.Presentation;

namespace ItrqTool.Integration.Tests.StaticValidationRuleInject;

/// <summary>
/// End-to-end runs through the workflow engine with the production composition root (real reader and writer).
/// Fact 1 runs the committed chained trial: StaticValidationRuleInject sets and clears rules, then
/// StaticValueInject writes values gated against those new rules. Fact 2: a rules-file parse error fails the
/// rules step and nothing is placed. Fact 3: existing template values that break a new rule are kept and warned.
/// </summary>
public sealed class StaticValidationRuleInjectEndToEndWorkflowTests
{
    private const string Rle = "RLE";

    private static DirectoryInfo FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }

    // RLE: an existing list rule on G2:G10, a value in G5; Lists: the vocabulary for a range-ref source.
    private static void WriteTemplate(string path)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(Rle);
        ws.Range("G2:G10").CreateDataValidation().List("\"Old1,Old2\"");
        ws.Cell("H2").Style.NumberFormat.Format = "0.00";
        var lists = wb.Worksheets.Add("Lists");
        lists.Cell("A1").Value = "Alpha";
        lists.Cell("A2").Value = "Beta";
        wb.SaveAs(path);
    }

    private const string TrialRules = """
        { "sheets": [ { "sheetName": "RLE", "rules": [
            { "address": "G5", "rule": null, "comment": "free text from now on" },
            { "address": "H2:H5", "rule": { "type": "wholeNumber", "operator": "between", "min": 1, "max": 10 } },
            { "address": "I2:I3", "rule": { "type": "list", "source": "Lists!$A$1:$A$2" } },
            { "address": "J2", "rule": { "type": "list", "values": ["Yes", "No"] } } ] } ] }
        """;

    private const string TrialValues = """
        { "sheets": [ { "sheetName": "RLE", "entries": [
            { "address": "G5", "type": "text",   "value": "anything" },
            { "address": "H2", "type": "number", "value": 7 },
            { "address": "H3", "type": "number", "value": 50 },
            { "address": "I2", "type": "text",   "value": "Alpha" },
            { "address": "J2", "type": "text",   "value": "Yes" } ] } ] }
        """;

    private sealed record RunOutcome(WorkflowSessionStatus Status, IReadOnlyDictionary<string, TaskResult> Results);

    private static async Task<RunOutcome> RunWorkflow(string workflowsDir, string hierarchicalPath)
    {
        var workflowDataRoot = Path.Combine(Path.GetTempPath(), "ItrqTool-svri-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowDataRoot);
        try
        {
            var services = new ServiceCollection();
            services.AddItrqToolServices(workflowsDir, workflowDataRoot);
            using var sp = services.BuildServiceProvider();

            var loadResult = sp.GetRequiredService<IWorkflowLoader>().LoadAll();
            loadResult.Failures.Should().BeEmpty("the workflow JSON must load without errors");
            var workflow = loadResult.Workflows.Single(w => w.HierarchicalPath == hierarchicalPath);
            var session = sp.GetRequiredService<WorkflowSessionFactory>().Create(workflow);

            var results = new Dictionary<string, TaskResult>();
            while (session.Status is WorkflowSessionStatus.ReadyToRun or WorkflowSessionStatus.AwaitingReview)
            {
                var node = workflow.Nodes[session.CurrentIndex];
                results[node.Id] = await session.RunCurrentTaskAsync();
            }
            return new RunOutcome(session.Status, results);
        }
        finally
        {
            try { Directory.Delete(workflowDataRoot, recursive: true); } catch (IOException) { }
        }
    }

    // A temp rules-only workflow over its own fixture folder (parallel-safe).
    private static string WriteRulesWorkflow(string workflowsDir, string id)
    {
        var json = $$"""
            {
              "hierarchicalPath": "{{id}}",
              "name": "{{id}}",
              "tasks": [
                { "id": "load-target", "type": "StaticFileSource", "inputs": {},
                  "outputs": { "output": "t.xlsx" },
                  "parameters": { "sourcePath": "trial-workbooks/{{id}}/target_template.xlsx" } },
                { "id": "set-rules", "type": "StaticValidationRuleInject",
                  "inputs": { "targetTemplate": "load-target.output" },
                  "outputs": { "output": "r.xlsx" },
                  "parameters": { "validationRulesFullFilename": "trial-workbooks/{{id}}/rules.json" } },
                { "id": "sink", "type": "StaticFileSink", "inputs": { "input": "set-rules.output" }, "outputs": {},
                  "parameters": { "destinationFolder": "inject-output/{{id}}", "destinationFileName": "out.xlsx" } }
              ]
            }
            """;
        File.WriteAllText(Path.Combine(workflowsDir, id + ".json"), json);
        return Path.Combine(AppContext.BaseDirectory, "inject-output", id, "out.xlsx");
    }

    private static IReadOnlyDictionary<string, ExcelCellStructure> ReadBack(string path, params string[] ranges)
        => new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance)
            .ReadCells(path, Rle, ranges);

    [Fact]
    public async Task ChainedTrial_RulesWritten_ValuesGatedAgainstTheNewRules()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "static-validation-rule-inject");
        Directory.CreateDirectory(fixtures);
        WriteTemplate(Path.Combine(fixtures, "target_template.xlsx"));
        File.WriteAllText(Path.Combine(fixtures, "rules.json"), TrialRules);
        File.WriteAllText(Path.Combine(fixtures, "values.json"), TrialValues);

        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-svri-wf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        var sinkDestination = Path.Combine(AppContext.BaseDirectory,
            "inject-output", "static-validation-rule-inject", "static_validation_rule_injected.xlsx");
        try { File.Delete(sinkDestination); } catch (IOException) { }

        try
        {
            File.Copy(
                Path.Combine(FindSolutionRoot().FullName, "workflows", "static-validation-rule-inject-trial.json"),
                Path.Combine(workflowsDir, "static-validation-rule-inject-trial.json"));

            var outcome = await RunWorkflow(workflowsDir, "static-validation-rule-inject-trial");

            outcome.Status.Should().Be(WorkflowSessionStatus.Completed);
            outcome.Results["set-rules"].Messages.Should().ContainSingle().Which.Text.Should().Be(
                "Set 3 data-validation rule(s) and cleared 1 in 1 sheet(s) ('RLE') from 'rules.json'.");
            var valueErrors = outcome.Results["inject-values"].Messages
                .Where(m => m.Severity == MessageSeverity.Error).Select(m => m.Text).ToList();
            valueErrors.Should().ContainSingle().Which.Should().StartWith(
                "'RLE'!H3: value '50' does not conform to the target data-validation rule",
                "H3 is gated against the rule the first step wrote");

            var cells = ReadBack(sinkDestination, "G2:G10", "H2:H5", "I2:I3", "J2");
            cells["G5"].DataValidationType.Should().BeNull("G5's rule was cleared");
            foreach (var addr in new[] { "G2", "G4", "G6", "G10" })
                cells[addr].DataValidationFormula.Should().Be("\"Old1,Old2\"", $"{addr} keeps the old rule");
            cells["H2"].DataValidationType.Should().Be("WholeNumber");
            cells["H5"].DataValidationOperator.Should().Be("Between");
            cells["I3"].DataValidationFormula.Should().Be("Lists!$A$1:$A$2");
            cells["J2"].DataValidationFormula.Should().Be("\"Yes,No\"");

            cells["G5"].TextValue.Should().Be("anything", "a cleared cell takes any value");
            cells["H2"].NativeValue.Should().Be(7d);
            cells["H3"].TextValue.Should().BeEmpty("50 breaks the new rule and was skipped");
            cells["I2"].TextValue.Should().Be("Alpha");
            cells["J2"].TextValue.Should().Be("Yes");

            using var wb = new XLWorkbook(sinkDestination);
            wb.Worksheet(Rle).Cell("H2").Style.NumberFormat.Format.Should().Be("0.00");
        }
        finally
        {
            try { Directory.Delete(workflowsDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(fixtures, recursive: true); } catch (IOException) { }
            try { File.Delete(sinkDestination); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task ParseError_RulesStepFails_SinkNeverRuns_NoOutputFile()
    {
        const string id = "static-validation-rule-inject-bad";
        var fixtures = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", id);
        Directory.CreateDirectory(fixtures);
        WriteTemplate(Path.Combine(fixtures, "target_template.xlsx"));
        File.WriteAllText(Path.Combine(fixtures, "rules.json"), """
            { "sheets": [ { "sheetName": "RLE", "rules": [
                { "address": "G2", "rule": { "type": "anyValue" } } ] } ] }
            """);

        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-svri-bad-wf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        var sinkDestination = WriteRulesWorkflow(workflowsDir, id);
        try { File.Delete(sinkDestination); } catch (IOException) { }

        try
        {
            var outcome = await RunWorkflow(workflowsDir, id);

            outcome.Status.Should().Be(WorkflowSessionStatus.Failed);
            outcome.Results["set-rules"].Messages.Should().ContainSingle().Which.Text.Should().Be(
                "sheets[0] 'RLE' rules[0] (G2): unknown type 'anyValue'; to remove a rule use \"rule\": null.");
            outcome.Results.Should().NotContainKey("sink");
            File.Exists(sinkDestination).Should().BeFalse();
        }
        finally
        {
            try { Directory.Delete(workflowsDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(fixtures, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task ExistingValuesBreakingTheNewRule_AreKept_AndWarned()
    {
        const string id = "static-validation-rule-inject-existing";
        var fixtures = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", id);
        Directory.CreateDirectory(fixtures);
        using (var wb = new XLWorkbook())
        {
            var ws = wb.Worksheets.Add(Rle);
            ws.Cell("G2").Value = "Yes";
            ws.Cell("G3").Value = "Maybe";
            ws.Cell("H2").Value = 99;
            wb.SaveAs(Path.Combine(fixtures, "target_template.xlsx"));
        }
        File.WriteAllText(Path.Combine(fixtures, "rules.json"), """
            { "sheets": [ { "sheetName": "RLE", "rules": [
                { "address": "G2:G3", "rule": { "type": "list", "values": ["Yes", "No"] } },
                { "address": "H2", "rule": { "type": "wholeNumber", "operator": "lessThan", "min": 10 } },
                { "address": "K1", "rule": null } ] } ] }
            """);

        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-svri-ex-wf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        var sinkDestination = WriteRulesWorkflow(workflowsDir, id);
        try { File.Delete(sinkDestination); } catch (IOException) { }

        try
        {
            var outcome = await RunWorkflow(workflowsDir, id);

            outcome.Status.Should().Be(WorkflowSessionStatus.Completed);
            outcome.Results["set-rules"].Messages.Where(m => m.Severity == MessageSeverity.Warning)
                .Select(m => m.Text).Should().Equal(
                    "'RLE'!G3: existing value 'Maybe' does not conform to the new data-validation rule (List: Yes | No); value kept",
                    "'RLE'!H2: existing value '99' does not conform to the new data-validation rule (Whole number, less than, 10); value kept",
                    "'RLE'!K1: no data-validation rule to clear");

            var cells = ReadBack(sinkDestination, "G2:G3", "H2");
            cells["G3"].TextValue.Should().Be("Maybe", "existing values are kept");
            cells["G3"].DataValidationType.Should().Be("List");
            cells["H2"].NativeValue.Should().Be(99d);
            cells["H2"].DataValidationType.Should().Be("WholeNumber");
        }
        finally
        {
            try { Directory.Delete(workflowsDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(fixtures, recursive: true); } catch (IOException) { }
            try { File.Delete(sinkDestination); } catch (IOException) { }
        }
    }
}
