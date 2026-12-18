using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// GCL v01 validation ("Gross costs and losses" sheet). Reads the current response and the empty
/// template at the cells their structure file declares (<see cref="GclReader"/>), gates both workbooks'
/// title and table headers (worksheet-structure gate) and field labels (<see cref="GclLabelGate"/>,
/// halts), joins the rows by key (<see cref="GclAligner"/>), runs
/// <see cref="ValidationPipeline.RunFromAlignedGated{T}"/> with <see cref="GclV01Profile"/>, appends the
/// rows below the table (<see cref="GclRowOutsideTableCheck"/>) and writes a <see cref="ValidationReport"/>
/// JSON to <c>report</c>.
/// </summary>
/// <remarks>
/// Parameters: <c>structureFullFilename</c> (GCL v01 structure file, e.g. <c>configs/gcl-v01.json</c>;
/// governs the current response and the template; absolute, or relative to the application directory).
/// There is no previous response: the incidents belong to one reference year (user decision 2026-12-18).
/// Optional <c>severityOverrides</c> (<c>id=Severity;…</c>; ids are checked against the catalogue before
/// any workbook is read). Optional <c>requestedDataNotApplicable</c>: the <c>RequestedData</c> text of every
/// finding — the sheet has no requested-type column (default <c>N/A</c>; see <see cref="RequestedDataParameter"/>).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>. Output: <c>report</c>.
/// Succeeded semantics: false only on missing/invalid parameters, missing inputs/files, an invalid
/// structure file, a schema asset error or an unexpected exception (e.g. a missing sheet). Findings —
/// including Fatal and halts — are data.
/// </remarks>
public sealed class GrossCostsLossesValidationV01Task : IWorkflowTask
{
    private const string Version = "v01";

    private readonly IExcelStructureReader _structureReader;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<GrossCostsLossesValidationV01Task> _logger;

    public GrossCostsLossesValidationV01Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<GrossCostsLossesValidationV01Task> logger)
    {
        _structureReader = structureReader;
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "GrossCostsLossesValidation_v01";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            if (!ctx.Parameters.TryGetValue("structureFullFilename", out var structureRaw) ||
                string.IsNullOrEmpty(structureRaw))
                return Fail(messages, sw, "Required parameter(s) missing or empty: structureFullFilename.");
            var structurePath = ConfigPathResolver.Resolve(structureRaw);

            var parameterErrors = new List<string>();
            ctx.Parameters.TryGetValue(SeverityOverridesParameter.Key, out var rawOverrides);
            var severityOverrides = SeverityOverridesParameter.Parse(rawOverrides, parameterErrors);
            if (parameterErrors.Count > 0)
                return Fail(messages, sw, "Invalid task parameter(s): " + string.Join(" ", parameterErrors));

            if (!TryGetInput(ctx, "currentResponse", out var currentPath, messages) ||
                !TryGetInput(ctx, "emptyTemplate", out var templatePath, messages))
            {
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var reportPath = ctx.OutputPaths["report"];

            var missing = new List<string>();
            if (!File.Exists(structurePath)) missing.Add($"structureFullFilename: {structurePath}");
            if (!File.Exists(currentPath))   missing.Add($"currentResponse: {currentPath}");
            if (!File.Exists(templatePath))  missing.Add($"emptyTemplate: {templatePath}");
            if (missing.Count > 0)
                return Fail(messages, sw, "File(s) not found: " + string.Join("; ", missing));

            ct.ThrowIfCancellationRequested();

            GclStructure structure;
            try
            {
                structure = GclStructureLoader.Load(await File.ReadAllTextAsync(structurePath, ct), Version);
            }
            catch (ConfigException ex)
            {
                return Fail(messages, sw, $"Structure file error ({structurePath}): {ex.Message}");
            }

            // RequestedData of every finding (node parameter; default "N/A").
            var requestedDataNotApplicable = RequestedDataParameter.Read(ctx.Parameters);
            var profile = GclV01Profile.Build(structure)
                with { RequestedDataNotApplicable = requestedDataNotApplicable };

            // Override ids are checked before any workbook is read, so a typo fails even on a run the
            // label gate would halt.
            var catalogue = new FindingCatalogue(
                profile.BaselineDescriptors.Concat(profile.Extensions.SelectMany(e => e.Descriptors)));
            var unknownKeys = CatalogueValidation.UnknownOverrideKeys(severityOverrides, catalogue);
            if (unknownKeys.Count > 0)
                return Fail(messages, sw,
                    $"Invalid task parameter(s): {SeverityOverridesParameter.Key} names unknown finding id(s): " +
                    $"{string.Join(", ", unknownKeys)}.");

            ct.ThrowIfCancellationRequested();

            // Title and table headers, both workbooks against the structure file.
            var mediator = new InMemoryWorksheetStructureMediator(_structureReader, _strategies,
                new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema>
                {
                    [structure.SchemaRef] = structure.ToWorksheetSchema(),
                });
            var gate = StructureGate.VerifyAll(mediator, new[]
            {
                (currentPath,  structure.SchemaRef),
                (templatePath, structure.SchemaRef),
            }, requestedDataNotApplicable);
            if (gate.AssetFailed)
                return Fail(messages, sw, $"Worksheet-structure schema asset error: {gate.AssetErrorReason}");

            var cur = GclReader.Read(_structureReader, currentPath,  structure, scanBelowTable: true);
            var tmp = GclReader.Read(_structureReader, templatePath, structure, scanBelowTable: false);

            ct.ThrowIfCancellationRequested();

            var labelFindings = GclLabelGate.Verify(
                cur.LabelMismatches, tmp.LabelMismatches, severityOverrides, requestedDataNotApplicable);
            ValidationRunResult runResult;
            if (labelFindings.Count > 0)
            {
                runResult = new ValidationRunResult(labelFindings, Halted: true);
            }
            else
            {
                var pipeline = ValidationPipeline.RunFromAlignedGated(
                    GclAligner.Align(cur.Rows, tmp.Rows), profile, severityOverrides, messages, ct);
                var outside = GclRowOutsideTableCheck.Emit(
                    cur.RowsOutsideTable, structure.Table!.LastRow!.Value, severityOverrides, requestedDataNotApplicable);
                runResult = outside.Count == 0
                    ? pipeline
                    : pipeline with { Findings = pipeline.Findings.Concat(outside).ToList() };
            }

            ct.ThrowIfCancellationRequested();

            var findings = gate.StructureFindings.Count == 0
                ? runResult.Findings
                : gate.StructureFindings.Concat(runResult.Findings).ToList();

            var report = new ValidationReport(
                structure.SheetName!, TaskType, findings, runResult.Halted ? true : (bool?)null);
            await File.WriteAllTextAsync(reportPath, ValidationReportSerializer.Serialize(report), ct);

            if (findings.Count == 0)
            {
                messages.Add(new(MessageSeverity.Info,
                    "No findings; validation report written with an empty findings list.", DateTimeOffset.Now));
            }
            else
            {
                var byEval = findings.GroupBy(f => f.Evaluation).OrderBy(g => g.Key)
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
            _logger.LogError(ex, "GCL v01 validation failed: {Message}", ex.Message);
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    private static TaskResult Fail(List<TaskMessage> messages, Stopwatch sw, string text)
    {
        messages.Add(new(MessageSeverity.Error, text, DateTimeOffset.Now));
        return new TaskResult(Succeeded: false, messages, sw.Elapsed);
    }

    private static bool TryGetInput(
        TaskExecutionContext ctx, string key, out string value, List<TaskMessage> messages)
    {
        if (ctx.InputPaths.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v))
        {
            value = v;
            return true;
        }
        messages.Add(new(MessageSeverity.Error, $"Required input missing or empty: {key}.", DateTimeOffset.Now));
        value = string.Empty;
        return false;
    }
}
