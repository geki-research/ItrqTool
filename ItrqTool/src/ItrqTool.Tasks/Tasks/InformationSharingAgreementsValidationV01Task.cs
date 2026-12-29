using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.InformationSharingAgreementsValidation;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// ISA v01 validation ("Information sharing agreements" sheet). Reads the current response, the empty
/// template and the previous response at the cells their structure files declare
/// (<see cref="IsaReader"/>), gates each workbook's title and table headers (worksheet-structure gate),
/// joins current and template rows by key (<see cref="IsaAligner"/>), runs
/// <see cref="ValidationPipeline.RunFromAlignedGated{T}"/> with <see cref="IsaV01Profile"/>, appends the
/// rows below the table (<see cref="IsaRowOutsideTableCheck"/>) and the agreements still active last
/// year that are not listed again (<see cref="IsaAgreementNotListedCheck"/>), and writes a
/// <see cref="ValidationReport"/> JSON to <c>report</c>.
/// </summary>
/// <remarks>
/// Parameters: <c>currentStructureFullFilename</c> (ISA v01 structure file, e.g. <c>configs/isa-v01.json</c>;
/// governs the current response and the template) and <c>previousStructureFullFilename</c> (the previous
/// year's ISA v01 structure file; governs the previous response; naming the same file twice is fine when
/// nothing changed); absolute, or relative to the application directory. Optional
/// <c>severityOverrides</c> (<c>id=Severity;…</c>; ids are checked against the catalogue before any
/// workbook is read). Optional <c>requestedDataNotApplicable</c>: the <c>RequestedData</c> text of every
/// finding — the sheet has no requested-type column (default <c>N/A</c>; see <see cref="RequestedDataParameter"/>).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>. Output: <c>report</c>.
/// Succeeded semantics: false only on missing/invalid parameters, missing inputs/files, an invalid
/// structure file, a schema asset error or an unexpected exception (e.g. a missing sheet). Findings —
/// including Fatal ones — are data.
/// </remarks>
public sealed class InformationSharingAgreementsValidationV01Task : IWorkflowTask
{
    private const string Version = "v01";

    private readonly IExcelStructureReader _structureReader;
    private readonly OverlappingRuleCollector _overlappingRules;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<InformationSharingAgreementsValidationV01Task> _logger;

    public InformationSharingAgreementsValidationV01Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<InformationSharingAgreementsValidationV01Task> logger)
    {
        _structureReader = _overlappingRules = new OverlappingRuleCollector(structureReader);
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "InformationSharingAgreementsValidation_v01";

    public Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct) =>
        _overlappingRules.RunAsync(ctx, ct, ValidateAsync);

    private async Task<TaskResult> ValidateAsync(TaskExecutionContext ctx, CancellationToken ct)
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
                return Fail(messages, sw,
                    $"Required parameter(s) missing or empty: {string.Join(", ", missingParams)}.");
            var currentStructurePath  = ConfigPathResolver.Resolve(currentStructureRaw);
            var previousStructurePath = ConfigPathResolver.Resolve(previousStructureRaw);

            var parameterErrors = new List<string>();
            KnownParameters.AddUnknown(ctx.Parameters, KnownParameters.TwoStructures, parameterErrors);
            ctx.Parameters.TryGetValue(SeverityOverridesParameter.Key, out var rawOverrides);
            var severityOverrides = SeverityOverridesParameter.Parse(rawOverrides, parameterErrors);
            if (parameterErrors.Count > 0)
                return Fail(messages, sw, "Invalid task parameter(s): " + string.Join(" ", parameterErrors));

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
            if (!File.Exists(currentPath))           missing.Add($"currentResponse: {currentPath}");
            if (!File.Exists(templatePath))          missing.Add($"emptyTemplate: {templatePath}");
            if (!File.Exists(previousPath))          missing.Add($"previousResponse: {previousPath}");
            if (missing.Count > 0)
                return Fail(messages, sw, "File(s) not found: " + string.Join("; ", missing));

            ct.ThrowIfCancellationRequested();

            IsaStructure structure, previousStructure;
            try
            {
                structure = IsaStructureLoader.Load(await JsonTextFile.ReadAsync(currentStructurePath, ct), Version);
            }
            catch (ConfigException ex)
            {
                return Fail(messages, sw, $"Structure file error ({currentStructurePath}): {ex.Message}");
            }
            try
            {
                previousStructure = IsaStructureLoader.Load(await JsonTextFile.ReadAsync(previousStructurePath, ct), Version);
            }
            catch (ConfigException ex)
            {
                return Fail(messages, sw, $"Structure file error ({previousStructurePath}): {ex.Message}");
            }

            // RequestedData of every finding (node parameter; default "N/A").
            var requestedDataNotApplicable = RequestedDataParameter.Read(ctx.Parameters);
            var profile = IsaV01Profile.Build(structure)
                with { RequestedDataNotApplicable = requestedDataNotApplicable };

            // Override ids are checked before any workbook is read.
            var catalogue = new FindingCatalogue(
                profile.BaselineDescriptors.Concat(profile.Extensions.SelectMany(e => e.Descriptors)));
            var unknownKeys = CatalogueValidation.UnknownOverrideKeys(severityOverrides, catalogue);
            if (unknownKeys.Count > 0)
                return Fail(messages, sw,
                    $"Invalid task parameter(s): {SeverityOverridesParameter.Key} names unknown finding id(s): " +
                    $"{string.Join(", ", unknownKeys)}.");

            ct.ThrowIfCancellationRequested();

            // Title and table headers, each workbook against its own structure file. Both files share the
            // SchemaRef isa/v01, so each gets its own mediator (current + template, then previous).
            var gate = VerifyStructure(currentPath, templatePath, structure, previousPath, previousStructure, requestedDataNotApplicable);
            if (gate.AssetFailed)
                return Fail(messages, sw, $"Worksheet-structure schema asset error: {gate.AssetErrorReason}");

            var cur = IsaReader.Read(_structureReader, currentPath,  structure,         scanBelowTable: true);
            var tmp = IsaReader.Read(_structureReader, templatePath, structure,         scanBelowTable: false);
            var prv = IsaReader.Read(_structureReader, previousPath, previousStructure, scanBelowTable: false, resolveLists: false);

            ct.ThrowIfCancellationRequested();

            var pipeline = ValidationPipeline.RunFromAlignedGated(
                IsaAligner.Align(cur.Rows, tmp.Rows), profile, severityOverrides, messages, ct);
            var outside = IsaRowOutsideTableCheck.Emit(
                cur.RowsOutsideTable, structure.Table!.LastRow!.Value, severityOverrides, requestedDataNotApplicable);
            var notListed = IsaAgreementNotListedCheck.Emit(
                cur.Rows, structure, prv.Rows, previousStructure, severityOverrides, requestedDataNotApplicable);
            var runResult = outside.Count == 0 && notListed.Count == 0
                ? pipeline
                : pipeline with { Findings = pipeline.Findings.Concat(outside).Concat(notListed).ToList() };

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
            _logger.LogError(ex, "ISA v01 validation failed: {Message}", ex.Message);
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    private StructureGateResult VerifyStructure(
        string currentPath, string templatePath, IsaStructure structure,
        string previousPath, IsaStructure previousStructure, string requestedDataNotApplicable)
    {
        var current = StructureGate.VerifyAll(MediatorFor(structure), new[] {
            (currentPath,  structure.SchemaRef),
            (templatePath, structure.SchemaRef),
        }, requestedDataNotApplicable);
        if (current.AssetFailed)
            return current;

        var previous = StructureGate.VerifyAll(MediatorFor(previousStructure), new[] {
            (previousPath, previousStructure.SchemaRef),
        }, requestedDataNotApplicable);
        if (previous.AssetFailed)
            return previous;

        return new StructureGateResult(false, null,
            current.StructureFindings.Concat(previous.StructureFindings).ToList());
    }

    private InMemoryWorksheetStructureMediator MediatorFor(IsaStructure structure) =>
        new(_structureReader, _strategies,
            new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema>
            {
                [structure.SchemaRef] = structure.ToWorksheetSchema(),
            });

    private static TaskResult Fail(List<TaskMessage> messages, Stopwatch sw, string text)
    {
        messages.Add(new(MessageSeverity.Error, text, DateTimeOffset.Now));
        return new TaskResult(Succeeded: false, messages, sw.Elapsed);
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
        messages.Add(new(MessageSeverity.Error, $"Required input missing or empty: {key}.", DateTimeOffset.Now));
        value = string.Empty;
        return false;
    }
}
