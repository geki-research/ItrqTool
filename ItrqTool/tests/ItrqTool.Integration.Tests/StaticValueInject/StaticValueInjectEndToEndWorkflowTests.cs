using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Presentation;

namespace ItrqTool.Integration.Tests.StaticValueInject;

/// <summary>
/// End-to-end runs of <c>StaticFileSource(targetTemplate) → StaticValueInject → StaticFileSink</c> through
/// the workflow engine with the production composition root (real reader and writer, no mocks).
/// Fact 1 runs the committed trial workflow: two sheets, every value type, a [[↵]] line break, formats kept.
/// Fact 2: a values-file parse error fails the inject; the sink never runs and nothing is placed.
/// Fact 3: DV-gated values — conforming ones written, violating ones skipped with Errors.
/// </summary>
public sealed class StaticValueInjectEndToEndWorkflowTests
{
    private const string Rle = "RLE";
    private const string Gd = "General Data";

    private static DirectoryInfo FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }

    // Two sheets with distinctive formats, so the test can prove the write keeps them.
    private static void WriteTemplate(string path)
    {
        using var wb = new XLWorkbook();
        var rle = wb.Worksheets.Add(Rle);
        rle.Cell("A1").Value = "keep-me";
        rle.Cell("G2").Style.NumberFormat.Format = "0.00";
        rle.Cell("I2").Style.Alignment.WrapText = true;
        var gd = wb.Worksheets.Add(Gd);
        gd.Cell("H5").Style.NumberFormat.Format = "dd.mm.yyyy";
        gd.Cell("J2").Value = "to be cleared";
        wb.SaveAs(path);
    }

    private const string TrialValues = """
        {
          "sheets": [
            {
              "sheetName": "RLE",
              "entries": [
                { "address": "G2", "type": "number",  "value": 42.5 },
                { "address": "I2", "type": "text",    "value": "Strengths: segregation of duties[[↵]]Weaknesses: none noted" },
                { "address": "K2", "type": "boolean", "value": true, "comment": "confirmed" }
              ]
            },
            {
              "sheetName": "General Data",
              "entries": [
                { "address": "H5", "type": "date",  "value": "2025-12-31" },
                { "address": "J2", "type": "empty", "value": null }
              ]
            }
          ]
        }
        """;

    private sealed record RunOutcome(WorkflowSessionStatus Status, TaskResult? Inject, bool SinkRan);

    private static async Task<RunOutcome> RunWorkflow(string workflowsDir, string hierarchicalPath)
    {
        var workflowDataRoot = Path.Combine(Path.GetTempPath(), "ItrqTool-svi-data-" + Guid.NewGuid().ToString("N"));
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

            TaskResult? inject = null;
            var sinkRan = false;
            while (session.Status is WorkflowSessionStatus.ReadyToRun or WorkflowSessionStatus.AwaitingReview)
            {
                var node = workflow.Nodes[session.CurrentIndex];
                var result = await session.RunCurrentTaskAsync();
                if (node.Id == "inject") inject = result;
                if (node.Id == "sink") sinkRan = true;
            }
            return new RunOutcome(session.Status, inject, sinkRan);
        }
        finally
        {
            try { Directory.Delete(workflowDataRoot, recursive: true); } catch (IOException) { }
        }
    }

    // A temp workflow with the trial's shape over its own fixture folder (parallel-safe).
    private static string WriteWorkflow(string workflowsDir, string id, string fixtureFolder)
    {
        var json = $$"""
            {
              "hierarchicalPath": "{{id}}",
              "name": "{{id}}",
              "tasks": [
                { "id": "load-target", "type": "StaticFileSource", "inputs": {},
                  "outputs": { "output": "svi_target.xlsx" },
                  "parameters": { "sourcePath": "trial-workbooks/{{fixtureFolder}}/target_template.xlsx" } },
                { "id": "inject", "type": "StaticValueInject",
                  "inputs": { "targetTemplate": "load-target.output" },
                  "outputs": { "output": "svi_injected.xlsx" },
                  "parameters": { "valuesFullFilename": "trial-workbooks/{{fixtureFolder}}/values.json" } },
                { "id": "sink", "type": "StaticFileSink", "inputs": { "input": "inject.output" }, "outputs": {},
                  "parameters": { "destinationFolder": "inject-output/{{fixtureFolder}}", "destinationFileName": "out.xlsx" } }
              ]
            }
            """;
        File.WriteAllText(Path.Combine(workflowsDir, id + ".json"), json);
        return Path.Combine(AppContext.BaseDirectory, "inject-output", fixtureFolder, "out.xlsx");
    }

    [Fact]
    public async Task TrialWorkflow_RunsEndToEnd_TwoSheets_NativeTypes_FormatsKept()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "static-value-inject");
        Directory.CreateDirectory(fixtures);
        WriteTemplate(Path.Combine(fixtures, "target_template.xlsx"));
        File.WriteAllText(Path.Combine(fixtures, "values.json"), TrialValues);

        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-svi-wf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        var sinkDestination = Path.Combine(
            AppContext.BaseDirectory, "inject-output", "static-value-inject", "static_value_injected.xlsx");
        try { File.Delete(sinkDestination); } catch (IOException) { }

        try
        {
            File.Copy(
                Path.Combine(FindSolutionRoot().FullName, "workflows", "static-value-inject-trial.json"),
                Path.Combine(workflowsDir, "static-value-inject-trial.json"));

            var outcome = await RunWorkflow(workflowsDir, "static-value-inject-trial");

            outcome.Status.Should().Be(WorkflowSessionStatus.Completed,
                "inject messages: {0}", string.Join("; ", outcome.Inject?.Messages.Select(m => m.Text) ?? []));
            outcome.Inject!.Messages.Should().ContainSingle().Which.Text.Should().Be(
                "Injected 5 cell(s) into 2 sheet(s) ('RLE', 'General Data') from 'values.json'.");
            File.Exists(sinkDestination).Should().BeTrue();

            using var wb = new XLWorkbook(sinkDestination);
            var rle = wb.Worksheet(Rle);
            rle.Cell("G2").DataType.Should().Be(XLDataType.Number);
            rle.Cell("G2").GetValue<double>().Should().Be(42.5);
            rle.Cell("G2").Style.NumberFormat.Format.Should().Be("0.00");
            rle.Cell("I2").GetString().Should().Be("Strengths: segregation of duties\nWeaknesses: none noted",
                "[[↵]] must become a single LF");
            rle.Cell("I2").Style.Alignment.WrapText.Should().BeTrue();
            rle.Cell("K2").DataType.Should().Be(XLDataType.Boolean);
            rle.Cell("K2").GetBoolean().Should().BeTrue();
            rle.Cell("A1").GetString().Should().Be("keep-me");

            var gd = wb.Worksheet(Gd);
            gd.Cell("H5").DataType.Should().Be(XLDataType.DateTime);
            gd.Cell("H5").GetDateTime().Should().Be(new DateTime(2025, 12, 31));
            gd.Cell("H5").Style.NumberFormat.Format.Should().Be("dd.mm.yyyy");
            gd.Cell("J2").GetString().Should().BeEmpty("an 'empty' entry clears the cell");
        }
        finally
        {
            try { Directory.Delete(workflowsDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(fixtures, recursive: true); } catch (IOException) { }
            try { File.Delete(sinkDestination); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task ParseError_InjectFails_SinkNeverRuns_NoOutputFile()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "static-value-inject-bad");
        Directory.CreateDirectory(fixtures);
        WriteTemplate(Path.Combine(fixtures, "target_template.xlsx"));
        File.WriteAllText(Path.Combine(fixtures, "values.json"), """
            { "sheets": [ { "sheetName": "RLE", "entries": [
                { "address": "G2", "type": "number", "value": "42" },
                { "address": "G2:G3", "type": "text", "value": "a[[nl]]b" } ] } ] }
            """);

        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-svi-bad-wf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        var sinkDestination = WriteWorkflow(workflowsDir, "static-value-inject-bad", "static-value-inject-bad");
        try { File.Delete(sinkDestination); } catch (IOException) { }

        try
        {
            var outcome = await RunWorkflow(workflowsDir, "static-value-inject-bad");

            outcome.Status.Should().Be(WorkflowSessionStatus.Failed);
            outcome.Inject!.Succeeded.Should().BeFalse();
            outcome.Inject.Messages.Should().HaveCount(3).And.OnlyContain(m => m.Severity == MessageSeverity.Error);
            outcome.Inject.Messages.Select(m => m.Text).Should().Contain(
                "sheets[0] 'RLE' entries[0] (G2): type 'number' needs a JSON number, got string \"42\".");
            outcome.SinkRan.Should().BeFalse();
            File.Exists(sinkDestination).Should().BeFalse();
        }
        finally
        {
            try { Directory.Delete(workflowsDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(fixtures, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task DvGated_ConformingWritten_ViolatingSkippedWithErrors()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "trial-workbooks", "static-value-inject-dv");
        Directory.CreateDirectory(fixtures);
        var templatePath = Path.Combine(fixtures, "target_template.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.Worksheets.Add(Rle);
            ws.Range("G2:G3").CreateDataValidation().List("\"Yes,No\"");
            ws.Range("H2:H3").CreateDataValidation().WholeNumber.Between(1, 10);
            ws.Range("I2:I3").CreateDataValidation().Date.Between(new DateTime(2025, 1, 1), new DateTime(2025, 12, 31));
            wb.SaveAs(templatePath);
        }
        File.WriteAllText(Path.Combine(fixtures, "values.json"), """
            { "sheets": [ { "sheetName": "RLE", "entries": [
                { "address": "G2", "type": "text",   "value": "Yes" },
                { "address": "G3", "type": "text",   "value": "Maybe" },
                { "address": "H2", "type": "number", "value": 7 },
                { "address": "H3", "type": "text",   "value": "7" },
                { "address": "I2", "type": "date",   "value": "2025-06-30" },
                { "address": "I3", "type": "number", "value": 45838 } ] } ] }
            """);

        var workflowsDir = Path.Combine(Path.GetTempPath(), "ItrqTool-svi-dv-wf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workflowsDir);
        var sinkDestination = WriteWorkflow(workflowsDir, "static-value-inject-dv", "static-value-inject-dv");
        try { File.Delete(sinkDestination); } catch (IOException) { }

        try
        {
            var outcome = await RunWorkflow(workflowsDir, "static-value-inject-dv");

            outcome.Status.Should().Be(WorkflowSessionStatus.Completed, "a DV skip never fails the task");
            var errors = outcome.Inject!.Messages.Where(m => m.Severity == MessageSeverity.Error).Select(m => m.Text).ToList();
            errors.Should().HaveCount(3);
            errors.Should().Contain(t => t.StartsWith("'RLE'!G3: value 'Maybe' does not conform"));
            errors.Should().Contain("'RLE'!H3: text value not injected into a numeric/date cell; use type \"number\" or \"date\"");
            errors.Should().Contain("'RLE'!I3: numeric value not injected into a date/time cell");

            using var wbOut = new XLWorkbook(sinkDestination);
            var ws = wbOut.Worksheet(Rle);
            ws.Cell("G2").GetString().Should().Be("Yes");
            ws.Cell("H2").DataType.Should().Be(XLDataType.Number);
            ws.Cell("H2").GetValue<double>().Should().Be(7);
            ws.Cell("I2").DataType.Should().Be(XLDataType.DateTime);
            ws.Cell("I2").GetDateTime().Should().Be(new DateTime(2025, 6, 30));
            foreach (var skipped in new[] { "G3", "H3", "I3" })
                ws.Cell(skipped).IsEmpty().Should().BeTrue($"{skipped} was skipped by the DV gate");
        }
        finally
        {
            try { Directory.Delete(workflowsDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(fixtures, recursive: true); } catch (IOException) { }
            try { File.Delete(sinkDestination); } catch (IOException) { }
        }
    }
}
