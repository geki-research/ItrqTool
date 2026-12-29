using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.GclV01;
using ItrqTool.Integration.Tests.GclV02;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Integration.Tests.GdV02PrevV01;
using ItrqTool.Integration.Tests.IsaV01;
using ItrqTool.Integration.Tests.RleV01;
using ItrqTool.Integration.Tests.RlqV01;
using ItrqTool.Integration.Tests.RlqV02;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Tasks;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// Runs a validation task with the real reader and structure gate on a stack's clean workbooks, after editing one
/// or more of them. Without an edit every run gives no finding, so a finding comes from the edit alone.
/// </summary>
internal static class ValidationTrio
{
    public const string V01 = "v01", V02 = "v02", V02PrevV01 = "v02_prev_v01";

    public static string Dump(IEnumerable<ValidationFinding> findings) =>
        string.Join("; ", findings.Select(f => $"[{f.Evaluation}] {f.CellAddresses}: {f.CheckResult}"));

    public static ClosedXmlExcelStructureReader Reader() => new(NullLogger<ClosedXmlExcelStructureReader>.Instance);

    public static async Task<T> InTempDir<T>(Func<string, Task<T>> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-validation-trio", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { return await body(dir); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static void Edit(string path, Action<IXLWorksheet>? edit)
    {
        if (edit is null) return;
        using var wb = new XLWorkbook(path);
        edit(wb.Worksheets.First());
        wb.Save();
    }

    private static async Task<ValidationReport> Execute(
        IWorkflowTask task, string dir, string current, string template, string previous, Dictionary<string, string> parameters)
    {
        var report = Path.Combine(dir, "report.json");
        var result = await task.ExecuteAsync(new TaskExecutionContext(
            "validate",
            new Dictionary<string, string>
            {
                ["currentResponse"] = current, ["emptyTemplate"] = template, ["previousResponse"] = previous,
            },
            new Dictionary<string, string> { ["report"] = report }, NullLogger.Instance, dir)
        {
            Parameters = parameters,
        }, CancellationToken.None);
        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(report));
    }

    /// <summary>
    /// RLQ. Section One: header row 5, x1 = 6, x2 = 7, x3 = 8–10; Section Two: header row 12, x4 = 13. Xref column
    /// Q (v01) / R (v02).
    /// </summary>
    public static Task<ValidationReport> Rlq(string version, Action<IXLWorksheet>? current = null,
        Action<IXLWorksheet>? template = null, Action<IXLWorksheet>? previous = null,
        Action<Dictionary<string, string>>? parameters = null) => InTempDir(async dir =>
    {
        string At(string name) => Path.Combine(dir, name);
        var (c, t, p) = (At("current.xlsx"), At("template.xlsx"), At("previous.xlsx"));
        var v01Current = version == V01;
        if (v01Current) { RlqV01BaselineFactory.WriteCurrent(c); RlqV01BaselineFactory.WriteTemplate(t); }
        else            { RlqV02BaselineFactory.WriteCurrent(c); RlqV02BaselineFactory.WriteTemplate(t); }
        if (version == V02) RlqV02BaselineFactory.WritePrevious(p);
        else                RlqV01BaselineFactory.WritePrevious(p);
        Edit(c, current); Edit(t, template); Edit(p, previous);

        await File.WriteAllTextAsync(At("current.json"),
            v01Current ? RlqV01BaselineFactory.SyntheticStructureJson : RlqV02BaselineFactory.SyntheticStructureJson);
        await File.WriteAllTextAsync(At("previous.json"),
            version == V02 ? RlqV02BaselineFactory.SyntheticStructureJson : RlqV01BaselineFactory.SyntheticStructureJson);
        var settings = v01Current
            ? RlqV01BaselineFactory.TaskParameters(At("current.json"))
            : RlqV02BaselineFactory.TaskParameters(At("current.json"));
        settings["previousStructureFullFilename"] = At("previous.json");
        parameters?.Invoke(settings);

        IWorkflowTask task = version switch
        {
            V01 => new RiskLevelQuestionValidationV01Task(Reader(), StructureGateTestSupport.Strategies,
                NullLogger<RiskLevelQuestionValidationV01Task>.Instance),
            V02 => new RiskLevelQuestionValidationV02Task(Reader(), StructureGateTestSupport.Strategies,
                NullLogger<RiskLevelQuestionValidationV02Task>.Instance),
            _ => new RiskLevelQuestionValidationV02PrevV01Task(Reader(), StructureGateTestSupport.Strategies,
                NullLogger<RiskLevelQuestionValidationV02PrevV01Task>.Instance),
        };
        return await Execute(task, dir, c, t, p, settings);
    });

    /// <summary>
    /// GD v01, or v02 with a v01 previous response. G-CO: header row 3, Q1 row 4; G-ST: header row 10, Q2:A-01
    /// row 11, Q2:A-02 row 12. Xref column Q (v01) / R (v02).
    /// </summary>
    /// <param name="lastRow">Last data row of G-ST in both structure files (default: the fixture's).</param>
    public static Task<ValidationReport> Gd(string version, Action<IXLWorksheet>? current = null,
        Action<IXLWorksheet>? template = null, Action<IXLWorksheet>? previous = null, int? lastRow = null,
        Action<Dictionary<string, string>>? parameters = null) => InTempDir(async dir =>
    {
        string At(string name) => Path.Combine(dir, name);
        var (c, t, p) = (At("current.xlsx"), At("template.xlsx"), At("previous.xlsx"));
        if (version == V01) { GdV01BaselineFactory.WriteCurrent(c); GdV01BaselineFactory.WriteTemplate(t); }
        else                { GdV02PrevV01BaselineFactory.WriteCurrent(c); GdV02PrevV01BaselineFactory.WriteTemplate(t); }
        GdV01BaselineFactory.WritePrevious(p);
        Edit(c, current); Edit(t, template); Edit(p, previous);

        string Structure(string json)
        {
            var root = JsonNode.Parse(json)!.AsObject();
            if (lastRow is { } row) root["sections"]!.AsArray()[1]!["lastDataRow"] = row;
            return root.ToJsonString();
        }
        await File.WriteAllTextAsync(At("current.json"), Structure(version == V01
            ? GdV01BaselineFactory.SyntheticStructureJson
            : GdV02PrevV01BaselineFactory.SyntheticCurrentStructureJson));
        await File.WriteAllTextAsync(At("previous.json"), Structure(GdV01BaselineFactory.SyntheticStructureJson));

        var settings = new Dictionary<string, string>
        {
            ["currentStructureFullFilename"]  = At("current.json"),
            ["previousStructureFullFilename"] = At("previous.json"),
            ["deviationThreshold"]            = "0.25",
        };
        if (version != V01) settings["materialChangeExplanationTriggers"] = "Yes";
        parameters?.Invoke(settings);

        IWorkflowTask task = version == V01
            ? new GeneralDataValidationV01Task(Reader(), StructureGateTestSupport.Strategies,
                NullLogger<GeneralDataValidationV01Task>.Instance)
            : new GeneralDataValidationV02PrevV01Task(Reader(), StructureGateTestSupport.Strategies,
                NullLogger<GeneralDataValidationV02PrevV01Task>.Instance);
        return await Execute(task, dir, c, t, p, settings);
    });

    public static Task<ValidationReport> Gcl02(Action<IXLWorksheet>? current = null, Action<IXLWorksheet>? template = null) =>
        InTempDir(dir =>
        {
            var (c, t) = (Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"));
            GclV02Fixture.Write(c, GclV02Fixture.Kind.Current, edit: current);
            GclV02Fixture.Write(t, GclV02Fixture.Kind.Template, edit: template);
            return GclV02Fixture.Run(dir, c, t);
        });

    public static Task<ValidationReport> Gcl01(Action<IXLWorksheet>? current = null, Action<IXLWorksheet>? template = null) =>
        InTempDir(dir =>
        {
            var (c, t) = (Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"));
            GclV01Fixture.Write(c, GclV01Fixture.Kind.Current, edit: current);
            GclV01Fixture.Write(t, GclV01Fixture.Kind.Template, edit: template);
            return GclV01Fixture.Run(dir, c, t);
        });

    public static Task<ValidationReport> Isa(Action<IXLWorksheet>? current = null, Action<IXLWorksheet>? template = null,
        Action<IXLWorksheet>? previous = null) => InTempDir(dir =>
    {
        var (c, t, p) = (Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"));
        IsaV01Fixture.Write(c, IsaV01Fixture.Kind.Current, edit: current);
        IsaV01Fixture.Write(t, IsaV01Fixture.Kind.Template, edit: template);
        IsaV01Fixture.Write(p, IsaV01Fixture.Kind.Previous, edit: previous);
        return IsaV01Fixture.Run(dir, c, t, p);
    });

    public static Task<ValidationReport> Rle(Action<IXLWorksheet>? current = null, Action<IXLWorksheet>? template = null,
        Action<IXLWorksheet>? previous = null) => InTempDir(dir =>
    {
        var (c, t, p) = (Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"));
        RleV01Fixture.Write(c, RleV01Fixture.Kind.Current, edit: current);
        RleV01Fixture.Write(t, RleV01Fixture.Kind.Template, edit: template);
        RleV01Fixture.Write(p, RleV01Fixture.Kind.Previous, edit: previous);
        return RleV01Fixture.Run(dir, c, t, p);
    });
}
