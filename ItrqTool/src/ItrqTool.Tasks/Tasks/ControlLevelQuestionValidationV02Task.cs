using System.Diagnostics;
using System.Linq;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.ControlLevelQuestionValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// CLQ_v02 validation. Reads three Control-Level-Questions workbooks (the current
/// response, the empty template, and the previous response), aligns them, runs the
/// check catalogue (baseline + answer-stability extensions), and writes a
/// <see cref="ValidationReport"/> JSON to the <c>report</c> output.
/// </summary>
/// <remarks>
/// Parameters: <c>configurationFullFilename</c> (absolute path, or relative to the application directory (AppContext.BaseDirectory)).
/// Optional <c>requestedDataNotApplicable</c>: the <c>RequestedData</c> text of findings the requested data
/// does not apply to (default <c>N/A</c>; see <see cref="RequestedDataParameter"/>).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>.
/// Output: <c>report</c>.
/// Succeeded semantics: false only on unreadable/missing files or invalid config.
/// A Fatal finding does NOT fail the task.
/// </remarks>
public sealed class ControlLevelQuestionValidationV02Task : IWorkflowTask
{
    private readonly IExcelStructureReader _structureReader;
    private readonly IWorksheetStructureMediator _mediator;
    private readonly ILogger<ControlLevelQuestionValidationV02Task> _logger;

    public ControlLevelQuestionValidationV02Task(
        IExcelStructureReader structureReader,
        IWorksheetStructureMediator mediator,
        ILogger<ControlLevelQuestionValidationV02Task> logger)
    {
        _structureReader = structureReader;
        _mediator = mediator;
        _logger = logger;
    }

    public string TaskType => "ControlLevelQuestionValidation_v02";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            if (!TryGetParam(ctx, "configurationFullFilename", out var configPathRaw))
            {
                messages.Add(new(MessageSeverity.Error,
                    "Required parameter missing or empty: configurationFullFilename.",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }
            var configPath = ConfigPathResolver.Resolve(configPathRaw);

            if (!TryGetInput(ctx, "currentResponse", out var currentPath, messages) ||
                !TryGetInput(ctx, "emptyTemplate", out var templatePath, messages) ||
                !TryGetInput(ctx, "previousResponse", out var previousPath, messages))
            {
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var reportPath = ctx.OutputPaths["report"];

            var missing = new List<string>();
            if (!File.Exists(configPath))  missing.Add($"configurationFullFilename: {configPath}");
            if (!File.Exists(currentPath)) missing.Add($"currentResponse: {currentPath}");
            if (!File.Exists(templatePath)) missing.Add($"emptyTemplate: {templatePath}");
            if (!File.Exists(previousPath)) missing.Add($"previousResponse: {previousPath}");

            if (missing.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "File(s) not found: " + string.Join("; ", missing), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            ControlLevelQuestionValidationV02Config config;
            try
            {
                var configJson = await File.ReadAllTextAsync(configPath, ct);
                config = ConfigLoader.Load<ControlLevelQuestionValidationV02Config>(
                    configJson, c => c.Validate());
            }
            catch (ConfigException ex)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Configuration error ({configPath}): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            // RequestedData of findings it does not apply to (node parameter; default "N/A").
            var requestedDataNotApplicable = RequestedDataParameter.Read(ctx.Parameters);
            var profile = ClqV02Profile.Build(config)
                with { RequestedDataNotApplicable = requestedDataNotApplicable };

            var gate = StructureGate.VerifyAll(_mediator, new[] {
                (currentPath,  new WorksheetSchemaRef("clq", "v02")),
                (templatePath, new WorksheetSchemaRef("clq", "v02")),
                (previousPath, new WorksheetSchemaRef("clq", "v02")),
            }, requestedDataNotApplicable);
            if (gate.AssetFailed)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Worksheet-structure schema asset error: {gate.AssetErrorReason}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            IReadOnlyList<ValidationFinding> findings;
            try
            {
                var pipelineFindings = ValidationPipeline.Run<ClqV02Question>(
                    _structureReader,
                    currentPath,
                    templatePath,
                    previousPath,
                    profile,
                    config.SeverityOverrides,
                    messages,
                    ct);
                findings = gate.StructureFindings.Count == 0
                    ? pipelineFindings
                    : gate.StructureFindings.Concat(pipelineFindings).ToList();
            }
            catch (ConfigException ex)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Configuration error ({configPath}): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            var report = new ValidationReport(config.SheetName, TaskType, findings);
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
            ctx.Logger.LogError(ex, "CLQ v02 validation failed: {Message}", ex.Message);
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
