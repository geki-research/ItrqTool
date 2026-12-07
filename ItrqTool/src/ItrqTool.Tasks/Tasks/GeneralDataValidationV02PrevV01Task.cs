using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// GD v02 validation against a v01 previous year. Reads a v02 current response, the v02 empty template
/// and a v01 previous response; parses and DV-patches each with its own version's parser and patcher,
/// lifts the v01 previous into v02 shape (<see cref="GdV01ToV02Lift"/>), aligns with
/// <see cref="GdV02Aligner"/> (cross-year by XrefId only), and writes a <see cref="ValidationReport"/>
/// JSON to the <c>report</c> output.
/// </summary>
/// <remarks>
/// Mirrors <c>GeneralDataValidationV01Task</c>: structure gate, GD-local section-header gate (pre-align;
/// a mismatch halts the run but the task still Succeeds), then
/// <see cref="ValidationPipeline.RunFromAlignedGated{T}"/>.
/// <para>
/// Parameters: <c>currentConfigurationFullFilename</c> (GD v02 config, governs the current response and
/// the template, and supplies SeverityOverrides, DeviationThreshold and the M triggers) and
/// <c>previousConfigurationFullFilename</c> (GD v01 config, read only for the previous file's geometry:
/// columns, sheet name, sections; its SeverityOverrides and DeviationThreshold are not used).
/// Both are absolute, or relative to the application directory (AppContext.BaseDirectory).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>. Output: <c>report</c>.
/// Succeeded semantics: false only on missing parameters/inputs/files, invalid config, a schema asset
/// error, or an unexpected exception. A finding is data, not a failure.
/// </para>
/// </remarks>
public sealed class GeneralDataValidationV02PrevV01Task : IWorkflowTask
{
    private readonly IExcelStructureReader _structureReader;
    private readonly IWorksheetStructureMediator _mediator;
    private readonly ILogger<GeneralDataValidationV02PrevV01Task> _logger;

    public GeneralDataValidationV02PrevV01Task(
        IExcelStructureReader structureReader,
        IWorksheetStructureMediator mediator,
        ILogger<GeneralDataValidationV02PrevV01Task> logger)
    {
        _structureReader = structureReader;
        _mediator = mediator;
        _logger = logger;
    }

    public string TaskType => "GeneralDataValidation_v02_prev_v01";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            var missingParams = new List<string>();
            if (!TryGetParam(ctx, "currentConfigurationFullFilename", out var currentConfigRaw))
                missingParams.Add("currentConfigurationFullFilename");
            if (!TryGetParam(ctx, "previousConfigurationFullFilename", out var previousConfigRaw))
                missingParams.Add("previousConfigurationFullFilename");
            if (missingParams.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Required parameter(s) missing or empty: {string.Join(", ", missingParams)}.",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }
            var currentConfigPath  = ConfigPathResolver.Resolve(currentConfigRaw);
            var previousConfigPath = ConfigPathResolver.Resolve(previousConfigRaw);

            if (!TryGetInput(ctx, "currentResponse", out var currentPath, messages) ||
                !TryGetInput(ctx, "emptyTemplate", out var templatePath, messages) ||
                !TryGetInput(ctx, "previousResponse", out var previousPath, messages))
            {
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var reportPath = ctx.OutputPaths["report"];

            var missing = new List<string>();
            if (!File.Exists(currentConfigPath))  missing.Add($"currentConfigurationFullFilename: {currentConfigPath}");
            if (!File.Exists(previousConfigPath)) missing.Add($"previousConfigurationFullFilename: {previousConfigPath}");
            if (!File.Exists(currentPath))        missing.Add($"currentResponse: {currentPath}");
            if (!File.Exists(templatePath))       missing.Add($"emptyTemplate: {templatePath}");
            if (!File.Exists(previousPath))       missing.Add($"previousResponse: {previousPath}");

            if (missing.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "File(s) not found: " + string.Join("; ", missing), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            GdV02Config config;
            try
            {
                var json = await File.ReadAllTextAsync(currentConfigPath, ct);
                config = ConfigLoader.Load<GdV02Config>(json, c => c.ValidateForValidation());
            }
            catch (ConfigException ex)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Configuration error ({currentConfigPath}): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            GdV01Config previousConfig;
            try
            {
                var json = await File.ReadAllTextAsync(previousConfigPath, ct);
                previousConfig = ConfigLoader.Load<GdV01Config>(json, c => c.Validate());
            }
            catch (ConfigException ex)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Configuration error ({previousConfigPath}): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // Only the v01 config's geometry (columns, sheet, sections) is used; findings are governed by
            // the v02 config (its SeverityOverrides and DeviationThreshold). Say so if the v01 config carries overrides that would otherwise be expected
            // to apply.
            if (previousConfig.SeverityOverrides is { Count: > 0 })   // a JSON null counts as none
                messages.Add(new(MessageSeverity.Warning,
                    $"SeverityOverrides in {Path.GetFileName(previousConfigPath)} are ignored; severities " +
                    $"come from {Path.GetFileName(currentConfigPath)}.", DateTimeOffset.Now));

            ct.ThrowIfCancellationRequested();

            var profile        = GdV02Profile.Build(config, previousConfig.XrefIdColumn);
            // The v01 profile is built only for its Layout, so the previous file's sections are laid out
            // exactly as GD v01 validation lays them out.
            var previousLayout = GdV01Profile.Build(previousConfig).Layout;

            var gate = StructureGate.VerifyAll(_mediator, new[] {
                (currentPath,  new WorksheetSchemaRef("gd", "v02")),
                (templatePath, new WorksheetSchemaRef("gd", "v02")),
                (previousPath, new WorksheetSchemaRef("gd", "v01")),
            });
            if (gate.AssetFailed)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Worksheet-structure schema asset error: {gate.AssetErrorReason}",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var severityOverrides = config.SeverityOverrides;

            // Parse each workbook with its own version's parser and config.
            var parseMessages = new List<TaskMessage>();
            var cur = GdV02QuestionParser.Parse(
                _structureReader.ReadRows(currentPath,  config.SheetName), profile.Layout, config, parseMessages);
            var tmp = GdV02QuestionParser.Parse(
                _structureReader.ReadRows(templatePath, config.SheetName), profile.Layout, config, parseMessages);
            var prv = GdV01QuestionParser.Parse(
                _structureReader.ReadRows(previousPath, previousConfig.SheetName), previousLayout, previousConfig, parseMessages);
            messages.AddRange(parseMessages);

            // GD-local section-header gate (pre-align, fail-loud): a mismatch halts further processing,
            // but the task still Succeeds — it is a data/structure finding.
            var headerFindings = GdSectionHeaderGate.Verify(
                cur.SectionHeaderMismatches, tmp.SectionHeaderMismatches, prv.SectionHeaderMismatches,
                severityOverrides);
            ValidationRunResult runResult;
            if (headerFindings.Count > 0)
            {
                runResult = new ValidationRunResult(headerFindings, Halted: true);
            }
            else
            {
                var patchedCurrent = cur with
                {
                    Questions = GdV02DvPatcher.Patch(_structureReader, currentPath, config.SheetName, config, cur.Questions)
                };
                var patchedTemplate = tmp with
                {
                    Questions = GdV02DvPatcher.Patch(_structureReader, templatePath, config.SheetName, config, tmp.Questions)
                };
                var patchedPrevious = prv with
                {
                    Questions = GdDvPatcher.Patch(_structureReader, previousPath, previousConfig.SheetName, previousConfig, prv.Questions)
                };

                var alignment = GdV02Aligner.Align(
                    patchedCurrent, patchedTemplate, GdV01ToV02Lift.Lift(patchedPrevious));

                runResult = ValidationPipeline.RunFromAlignedGated(
                    alignment, profile, severityOverrides, messages, ct);
            }

            ct.ThrowIfCancellationRequested();

            var findings = gate.StructureFindings.Count == 0
                ? runResult.Findings
                : gate.StructureFindings.Concat(runResult.Findings).ToList();

            var report = new ValidationReport(
                config.SheetName, TaskType, findings,
                runResult.Halted ? true : (bool?)null);
            await File.WriteAllTextAsync(reportPath, ValidationReportSerializer.Serialize(report), ct);

            if (findings.Count == 0)
            {
                messages.Add(new(MessageSeverity.Info,
                    "No findings; validation report written with an empty findings list.",
                    DateTimeOffset.Now));
            }
            else
            {
                var byEval = findings
                    .GroupBy(f => f.Evaluation)
                    .OrderBy(g => g.Key)
                    .Select(g => $"{g.Count()} {g.Key}");
                messages.Add(new(MessageSeverity.Info,
                    $"{findings.Count} finding(s): {string.Join(", ", byEval)}.", DateTimeOffset.Now));
            }

            messages.Add(new(MessageSeverity.Info,
                $"Report written to {Path.GetFileName(reportPath)}.", DateTimeOffset.Now));

            return new TaskResult(Succeeded: true, messages, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            ctx.Logger.LogError(ex, "GD v02 (previous v01) validation failed: {Message}", ex.Message);
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    private static bool TryGetParam(TaskExecutionContext ctx, string key, out string value)
    {
        if (ctx.Parameters.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v))
        {
            value = v;
            return true;
        }
        value = string.Empty;
        return false;
    }

    private static bool TryGetInput(
        TaskExecutionContext ctx, string key, out string value, List<TaskMessage> messages)
    {
        if (ctx.InputPaths.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v))
        {
            value = v;
            return true;
        }
        messages.Add(new(MessageSeverity.Error,
            $"Required input missing or empty: {key}.", DateTimeOffset.Now));
        value = string.Empty;
        return false;
    }
}
