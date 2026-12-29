using System.Diagnostics;
using System.Linq;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.RiskLevelQuestionValidationV01;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// RLQ_v01 validation. Reads three Risk-Level-Questions workbooks (the current response,
/// the empty template, and the previous response), parses each with the multi-row
/// <see cref="RlqV01QuestionParser"/>, patches the answer and material-change DVs,
/// resolves range-ref List DVs, aligns them (cross-year by XrefId only), and writes a
/// <see cref="ValidationReport"/> JSON to the <c>report</c> output.
/// </summary>
/// <remarks>
/// Runs on the QuestionnaireValidation core like the CLQ validators, but parses with
/// <see cref="RlqV01QuestionParser"/> (NOT <c>QuestionParser.Parse</c>) and runs the IO-free
/// align-and-check half via <see cref="ValidationPipeline.RunFromParsedGated{T}"/> with the
/// identity-integrity gate. <c>RiskLevelQuestionValidationV02Task</c> mirrors this task.
/// <para>
/// Parameters: <c>currentStructureFullFilename</c> (RLQ v01 structure file, e.g. <c>configs/rlq-v01.json</c>;
/// governs the current response and the template) and <c>previousStructureFullFilename</c> (RLQ v01
/// structure file of the previous year; governs the previous response — name the current file again
/// when nothing changed). Both state the sheet, columns, sections and the row-2 headers the structure
/// gate checks (see <see cref="RlqStructure"/>; questionnaire <c>rlq</c> only); both are absolute, or
/// relative to the application directory (AppContext.BaseDirectory). Task settings:
/// <c>deviationThreshold</c> (required) and <c>severityOverrides</c> (optional) — see <see cref="ValidationTaskSettings"/>.
/// Optional <c>allowedEmptyAnswersFullFilename</c>: an <see cref="AllowedEmptyAnswerList"/> file
/// (questionnaire <c>rlq</c>, version <c>v01</c> — the CURRENT structure file's) listing the questions, by
/// XrefId, whose H and L cells may be blank (while H is blank, its requested explanations in K are not
/// required either); every listed question must exist in the empty template, or the task fails.
/// Optional <c>consistencyRulesFullFilename</c>: a <see cref="ConsistencyRuleList"/> file (same questionnaire and
/// version as the CURRENT structure file) with rules between numeric answers of the current response; every answer
/// a rule uses must be a numeric answer of the empty template, or the task fails.
/// Optional <c>requestedDataNotApplicable</c>: the <c>RequestedData</c> text of findings the requested data
/// does not apply to (default <c>N/A</c>; see <see cref="RequestedDataParameter"/>).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>.
/// Output: <c>report</c>.
/// Succeeded semantics: false only on missing/invalid parameters, missing inputs/files, an invalid
/// structure file, a schema asset error, or an unexpected exception (e.g. a missing sheet).
/// A finding is data, not a failure.
/// </para>
/// </remarks>
public sealed class RiskLevelQuestionValidationV01Task : IWorkflowTask
{
    private const string Version = "v01";

    private readonly IExcelStructureReader _structureReader;
    private readonly OverlappingRuleCollector _overlappingRules;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<RiskLevelQuestionValidationV01Task> _logger;

    public RiskLevelQuestionValidationV01Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<RiskLevelQuestionValidationV01Task> logger)
    {
        _structureReader = _overlappingRules = new OverlappingRuleCollector(structureReader);
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "RiskLevelQuestionValidation_v01";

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
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Required parameter(s) missing or empty: {string.Join(", ", missingParams)}.",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }
            var currentStructurePath  = ConfigPathResolver.Resolve(currentStructureRaw);
            var previousStructurePath = ConfigPathResolver.Resolve(previousStructureRaw);

            var parameterErrors = ValidationTaskSettings.TryParse(ctx.Parameters, withTriggers: false, out var settings);
            if (parameterErrors.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "Invalid task parameter(s): " + string.Join(" ", parameterErrors), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // Optional: questions the current response may leave empty (AllowedEmptyAnswerList).
            var allowedEmptyPath = TryGetParam(ctx, "allowedEmptyAnswersFullFilename", out var allowedEmptyRaw)
                ? ConfigPathResolver.Resolve(allowedEmptyRaw)
                : null;

            // Optional: rules between numeric answers (ConsistencyRuleList).
            var consistencyRulesPath = ConsistencyRuleParameter.ReadPath(ctx.Parameters);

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
            if (allowedEmptyPath is not null && !File.Exists(allowedEmptyPath))
                missing.Add($"allowedEmptyAnswersFullFilename: {allowedEmptyPath}");
            if (consistencyRulesPath is not null && !File.Exists(consistencyRulesPath))
                missing.Add($"{ConsistencyRuleParameter.Key}: {consistencyRulesPath}");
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

            // Both files load as RLQ v01, which guarantees the same column roles; only the geometry
            // (letters, headers, sections, sheet name) may differ between the years.
            var structure = await LoadStructureAsync(currentStructurePath, messages, ct);
            if (structure is null)
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            var previousStructure = await LoadStructureAsync(previousStructurePath, messages, ct);
            if (previousStructure is null)
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);

            // The task settings govern the findings; the previous file contributes geometry only
            // (columns, sheet, sections), so its config carries no threshold and no overrides.
            var config = structure.ToV01Config(settings!.DeviationThreshold, settings.SeverityOverrides, settings.DeviationMinimumValue);
            var previousConfig = previousStructure.ToV01Config(0, new Dictionary<string, FindingEvaluation>());

            AllowedEmptyAnswerList? allowedEmpty = null;
            if (allowedEmptyPath is not null)
            {
                try
                {
                    var allowedEmptyJson = await JsonTextFile.ReadAsync(allowedEmptyPath, ct);
                    allowedEmpty = AllowedEmptyAnswerList.Load(allowedEmptyJson, structure.SchemaRef);
                }
                catch (ConfigException ex)
                {
                    messages.Add(new(MessageSeverity.Error,
                        $"Allowed-empty answers file error ({allowedEmptyPath}): {ex.Message}", DateTimeOffset.Now));
                    return new TaskResult(Succeeded: false, messages, sw.Elapsed);
                }
            }

            ct.ThrowIfCancellationRequested();

            // Like the allowed-empty list, the rules concern the current response, so they mirror ITS structure file.
            var (consistencyRules, consistencyRulesError) =
                await ConsistencyRuleParameter.LoadAsync(consistencyRulesPath, structure.SchemaRef, ct);
            if (consistencyRulesError is not null)
            {
                messages.Add(new(MessageSeverity.Error, consistencyRulesError, DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // RequestedData of findings it does not apply to (node parameter; default "N/A").
            var requestedDataNotApplicable = RequestedDataParameter.Read(ctx.Parameters);
            var profile = RlqV01Profile.Build(config, previousConfig.XrefIdColumn, allowedEmpty?.Keys, consistencyRules)
                with { RequestedDataNotApplicable = requestedDataNotApplicable };
            // Built from the previous config only for its sheet, Layout and DV-role columns.
            var previousProfile = RlqV01Profile.Build(previousConfig);

            // The structure gate checks the headers stated in the two structure files themselves. Both
            // files share the SchemaRef rlq/v01, so each gets its own mediator; the gate runs current and
            // template first, then previous — the same order (and so the same findings) as one gate.
            var gate = VerifyStructure(currentPath, templatePath, structure, previousPath, previousStructure, requestedDataNotApplicable);
            if (gate.AssetFailed)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Worksheet-structure schema asset error: {gate.AssetErrorReason}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // Read once: the section-header stop and the parsers use the same rows.
            var currentRows  = _overlappingRules.ReadRows(currentPath,  profile.SheetName, profile.Layout);
            var templateRows = _overlappingRules.ReadRows(templatePath, profile.SheetName, profile.Layout);
            var previousRows = _overlappingRules.ReadRows(previousPath, previousProfile.SheetName, previousProfile.Layout);
            ct.ThrowIfCancellationRequested();

            // A wrong or empty section header in any workbook ends the run: the declared rows do not fit the sheet.
            var headerFindings = SectionHeaderGate.Verify(
                new(currentRows,  structure.Columns!.Text!.Column!,         structure.NameExpectations()),
                new(templateRows, structure.Columns!.Text!.Column!,         structure.NameExpectations()),
                new(previousRows, previousStructure.Columns!.Text!.Column!, previousStructure.NameExpectations()),
                config.SeverityOverrides, requestedDataNotApplicable);
            if (headerFindings.Count > 0)
            {
                await ValidationReportOutput.WriteAsync(reportPath, config.SheetName, TaskType,
                    [.. gate.StructureFindings, .. headerFindings], halted: true, messages, ct);
                return new TaskResult(Succeeded: true, messages, sw.Elapsed);
            }

            var current  = ParsePatch(currentPath,  currentRows,  profile,         config,         messages);
            var template = ParsePatch(templatePath, templateRows, profile,         config,         messages);
            var previous = ParsePatch(previousPath, previousRows, previousProfile, previousConfig, messages, resolveLists: false);

            // Every listed allowed-empty question must exist in the empty template, so a typo cannot
            // silently stop protecting a question. Skipped when the template cannot be trusted (it failed
            // the structure gate or has a blank or duplicated XrefId): that run already reports a Fatal.
            if (allowedEmpty is not null && gate.StructureFindings.Count == 0 && HasCleanKeys(template))
            {
                var unknown = allowedEmpty.NotIn(template.Select(q => q.XrefId!));
                if (unknown.Count > 0)
                {
                    messages.Add(new(MessageSeverity.Error,
                        $"Allowed-empty answers file error ({allowedEmptyPath}): not in the empty template: " +
                        $"{string.Join(", ", unknown)}.", DateTimeOffset.Now));
                    return new TaskResult(Succeeded: false, messages, sw.Elapsed);
                }
            }

            // Every answer a consistency rule uses must be a numeric answer of the empty template, so a typo cannot
            // silently switch a rule off. Skipped, as above, when the template cannot be trusted.
            if (gate.StructureFindings.Count == 0 && HasCleanKeys(template)
                && ConsistencyRuleParameter.TemplateError(consistencyRules, consistencyRulesPath,
                    template.Select(q => (q.XrefId!, q.AnswerDvType))) is { } rulesError)
            {
                messages.Add(new(MessageSeverity.Error, rulesError, DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ValidationRunResult runResult;
            try
            {
                // Gated entry: RLQ opts into the identity-integrity gate (HaltOnMalformedKeys),
                // so a malformed XrefId in any workbook yields ONLY the gate findings + Halted=true.
                runResult = ValidationPipeline.RunFromParsedGated(
                    current, template, previous,
                    profile, config.SeverityOverrides, messages, ct);
            }
            catch (ConfigException ex)
            {
                // Unknown severityOverrides ids are only known once the finding catalogue is assembled.
                messages.Add(new(MessageSeverity.Error,
                    $"Invalid task parameter(s): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            var findings = gate.StructureFindings.Count == 0
                ? runResult.Findings
                : gate.StructureFindings.Concat(runResult.Findings).ToList();
            await ValidationReportOutput.WriteAsync(
                reportPath, config.SheetName, TaskType, findings, runResult.Halted, messages, ct);

            return new TaskResult(Succeeded: true, messages, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            ctx.Logger.LogError(ex, "RLQ v01 validation failed: {Message}", ex.Message);
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    // Loads an RLQ v01 structure file (questionnaire "rlq" only: RLQ-ED has no validation task).
    // A problem is reported as one Error message and null is returned.
    private static async Task<RlqStructure?> LoadStructureAsync(
        string path, List<TaskMessage> messages, CancellationToken ct)
    {
        try
        {
            var json = await JsonTextFile.ReadAsync(path, ct);
            return RlqStructureLoader.Load(json, Version, [RlqStructure.QuestionnaireId]);
        }
        catch (ConfigException ex)
        {
            messages.Add(new(MessageSeverity.Error,
                $"Structure file error ({path}): {ex.Message}", DateTimeOffset.Now));
            return null;
        }
    }

    private StructureGateResult VerifyStructure(
        string currentPath, string templatePath, RlqStructure structure,
        string previousPath, RlqStructure previousStructure, string requestedDataNotApplicable)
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

    private InMemoryWorksheetStructureMediator MediatorFor(RlqStructure structure) =>
        new(_structureReader, _strategies,
            new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema>
            {
                [structure.SchemaRef] = structure.ToWorksheetSchema(),
            });

    // Parse the rows with the RLQ multi-row parser, then patch each DV role. Patch returns
    // a NEW list — reassign each time, exactly as ValidationPipeline.Run does. Then resolve
    // range-ref / named-range List DVs for H (answer) and L (material-change).
    private IReadOnlyList<RlqV01Question> ParsePatch(
        string path,
        IReadOnlyList<ExcelRowStructure> rows,
        ValidationPipelineProfile<RlqV01Question> profile,
        RlqV01Config config,
        ICollection<TaskMessage> messages,
        bool resolveLists = true)
    {
        var parsed = RlqV01QuestionParser.Parse(rows, profile.Layout, config, messages);
        foreach (var (column, applyDv) in profile.DvRoles)
            parsed = DvPatcher.Patch(_structureReader, path, profile.SheetName, column, parsed, applyDv);
        if (!resolveLists)
            return parsed;   // no check uses the lists of the previous response

        // 5a-iv: resolve range-ref List DVs (inline already resolved in the profile ApplyDv).
        parsed = DvRangeRefResolver.Resolve(
            _structureReader, path, profile.SheetName, parsed,
            dvTypeSelector:            q => q.AnswerDvType,
            dvFormulaSelector:         q => q.AnswerDvFormula,
            currentListValuesSelector: q => q.AnswerDvListValues,
            stampListValues:           (q, vals) => q with { AnswerDvListValues = vals });
        parsed = DvRangeRefResolver.Resolve(
            _structureReader, path, profile.SheetName, parsed,
            q => q.MaterialChangeDvType,
            q => q.MaterialChangeDvFormula,
            q => q.MaterialChangeDvListValues,
            (q, vals) => q with { MaterialChangeDvListValues = vals });

        return parsed;
    }

    // True when every question of the workbook has a non-blank XrefId that no other question shares
    // (the parser emits a row with a blank XrefId as a record with XrefId = null).
    private static bool HasCleanKeys(IReadOnlyList<RlqV01Question> questions) =>
        questions.All(q => !string.IsNullOrWhiteSpace(q.XrefId))
        && questions.Select(q => q.XrefId).Distinct(StringComparer.Ordinal).Count() == questions.Count;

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
