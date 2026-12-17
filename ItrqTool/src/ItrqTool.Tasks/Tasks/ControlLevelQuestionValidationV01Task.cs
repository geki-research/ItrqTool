using System.Diagnostics;
using System.Linq;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.ControlLevelQuestionValidationV01;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// CLQ_v01 validation. Reads three Control-Level-Questions workbooks (the current response,
/// the empty template, and the previous response), aligns them, runs the version-neutral
/// baseline check catalogue (no extensions — v01 has no answer-stability column), and writes
/// a <see cref="ValidationReport"/> JSON to the <c>report</c> output.
/// </summary>
/// <remarks>
/// Parameters: <c>currentStructureFullFilename</c> (CLQ v01 structure file, e.g. <c>configs/clq-v01.json</c>;
/// governs the current response and the template) and <c>previousStructureFullFilename</c> (CLQ v01 structure
/// file of the previous year; governs the previous response — name the current file again when nothing
/// changed). Both state the sheet, columns, chapters, sections and the headers the structure gate checks
/// (see <see cref="ClqStructure"/>); both are absolute, or relative to the application directory
/// (AppContext.BaseDirectory). Task settings: <c>allowedAnswers</c> and
/// <c>deviationThreshold</c> (required) and <c>severityOverrides</c> (optional; <c>allowedStabilityAnswers</c>
/// is v02's and rejected here) — see <see cref="ClqValidationTaskSettings"/>.
/// Optional <c>requestedDataNotApplicable</c>: the <c>RequestedData</c> text of findings the requested data
/// does not apply to (default <c>N/A</c>; see <see cref="RequestedDataParameter"/>).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>.
/// Output: <c>report</c>.
/// Succeeded semantics: false only on missing/invalid parameters, missing inputs/files, an invalid
/// structure file, a schema asset error, or an unexpected exception (e.g. a missing sheet).
/// A Fatal finding does NOT fail the task.
/// </remarks>
public sealed class ControlLevelQuestionValidationV01Task : IWorkflowTask
{
    private const string Version = "v01";

    private readonly IExcelStructureReader _structureReader;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<ControlLevelQuestionValidationV01Task> _logger;

    public ControlLevelQuestionValidationV01Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<ControlLevelQuestionValidationV01Task> logger)
    {
        _structureReader = structureReader;
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "ControlLevelQuestionValidation_v01";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            var missingParams = new List<string>();
            if (!TryGetParam(ctx, "currentStructureFullFilename", out var currentStructureRaw))
                missingParams.Add("currentStructureFullFilename");
            if (!TryGetParam(ctx, "previousStructureFullFilename", out var previousStructureRaw))
                missingParams.Add("previousStructureFullFilename");
            if (missingParams.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Required parameter(s) missing or empty: {string.Join(", ", missingParams)}.",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }
            var currentStructurePath  = ConfigPathResolver.Resolve(currentStructureRaw);
            var previousStructurePath = ConfigPathResolver.Resolve(previousStructureRaw);

            var parameterErrors = ClqValidationTaskSettings.TryParse(ctx.Parameters, withStability: false, out var settings);
            if (parameterErrors.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "Invalid task parameter(s): " + string.Join(" ", parameterErrors), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            if (!TryGetInput(ctx, "currentResponse", out var currentPath, messages) ||
                !TryGetInput(ctx, "emptyTemplate", out var templatePath, messages) ||
                !TryGetInput(ctx, "previousResponse", out var previousPath, messages))
            {
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var reportPath = ctx.OutputPaths["report"];

            var missing = new List<string>();
            if (!File.Exists(currentStructurePath))  missing.Add($"currentStructureFullFilename: {currentStructurePath}");
            if (!File.Exists(previousStructurePath)) missing.Add($"previousStructureFullFilename: {previousStructurePath}");
            if (!File.Exists(currentPath))  missing.Add($"currentResponse: {currentPath}");
            if (!File.Exists(templatePath)) missing.Add($"emptyTemplate: {templatePath}");
            if (!File.Exists(previousPath)) missing.Add($"previousResponse: {previousPath}");

            if (missing.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "File(s) not found: " + string.Join("; ", missing), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            // Both files load as CLQ v01, which guarantees the same column roles; only the geometry
            // (letters, headers, chapters, sections, sheet name) may differ between the years.
            var structure = await LoadStructureAsync(currentStructurePath, messages, ct);
            if (structure is null)
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            var previousStructure = await LoadStructureAsync(previousStructurePath, messages, ct);
            if (previousStructure is null)
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);

            // The task settings govern the findings; the previous config is used for its geometry only
            // (sheet, layout, record factory, DV-role columns).
            var config = structure.ToV01Config(settings!);
            var previousConfig = previousStructure.ToV01Config(settings!);

            ct.ThrowIfCancellationRequested();

            // RequestedData of findings it does not apply to (node parameter; default "N/A").
            var requestedDataNotApplicable = RequestedDataParameter.Read(ctx.Parameters);
            var profile = ClqV01Profile.Build(config, previousConfig.XrefIdColumn)
                with { RequestedDataNotApplicable = requestedDataNotApplicable };
            var previousProfile = ClqV01Profile.Build(previousConfig);

            // The structure gate checks the headers stated in the two structure files themselves. Both
            // files share the SchemaRef clq/v01, so each gets its own mediator; the gate runs current and
            // template first, then previous — the same order (and so the same findings) as one gate.
            var gate = VerifyStructure(currentPath, templatePath, structure, previousPath, previousStructure, requestedDataNotApplicable);
            if (gate.AssetFailed)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Worksheet-structure schema asset error: {gate.AssetErrorReason}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            IReadOnlyList<ValidationFinding> findings;
            try
            {
                var pipelineFindings = ValidationPipeline.Run<ClqV01Question>(
                    _structureReader,
                    currentPath,
                    templatePath,
                    previousPath,
                    profile,
                    previousProfile,
                    config.SeverityOverrides,
                    messages,
                    ct);
                findings = gate.StructureFindings.Count == 0
                    ? pipelineFindings
                    : gate.StructureFindings.Concat(pipelineFindings).ToList();
            }
            catch (ConfigException ex)
            {
                // Unknown severityOverrides ids are only known once the finding catalogue is assembled.
                messages.Add(new(MessageSeverity.Error,
                    $"Invalid task parameter(s): {ex.Message}", DateTimeOffset.Now));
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
            ctx.Logger.LogError(ex, "CLQ v01 validation failed: {Message}", ex.Message);
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    // Loads a CLQ v01 structure file. A problem is reported as one Error message and null is returned.
    private static async Task<ClqStructure?> LoadStructureAsync(
        string path, List<TaskMessage> messages, CancellationToken ct)
    {
        try
        {
            var json = await File.ReadAllTextAsync(path, ct);
            return ClqStructureLoader.Load(json, Version);
        }
        catch (ConfigException ex)
        {
            messages.Add(new(MessageSeverity.Error,
                $"Structure file error ({path}): {ex.Message}", DateTimeOffset.Now));
            return null;
        }
    }

    private StructureGateResult VerifyStructure(
        string currentPath, string templatePath, ClqStructure structure,
        string previousPath, ClqStructure previousStructure, string requestedDataNotApplicable)
    {
        var current = StructureGate.VerifyAll(MediatorFor(structure), new[] {
            (currentPath,  structure.SchemaRef),
            (templatePath, structure.SchemaRef),
        }, requestedDataNotApplicable);
        if (current.AssetFailed)
            return current;   // first asset error wins, as in one VerifyAll

        var previous = StructureGate.VerifyAll(MediatorFor(previousStructure), new[] {
            (previousPath, previousStructure.SchemaRef),
        }, requestedDataNotApplicable);
        if (previous.AssetFailed)
            return previous;

        return new StructureGateResult(false, null,
            current.StructureFindings.Concat(previous.StructureFindings).ToList());
    }

    private InMemoryWorksheetStructureMediator MediatorFor(ClqStructure structure) =>
        new(_structureReader, _strategies,
            new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema>
            {
                [structure.SchemaRef] = structure.ToWorksheetSchema(),
            });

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
