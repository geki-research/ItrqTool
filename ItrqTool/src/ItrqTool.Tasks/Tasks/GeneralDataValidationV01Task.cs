using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// GD_v01 validation. Reads three General-Data workbooks (the current response, the empty template,
/// and the previous response), parses each with <see cref="GdV01QuestionParser"/>, patches DV with
/// <see cref="GdDvPatcher"/>, aligns with <see cref="GdV01Aligner"/>
/// (cross-year by XrefId only), and writes a <see cref="ValidationReport"/> JSON to the <c>report</c> output.
/// </summary>
/// <remarks>
/// Mirrors <c>RiskLevelQuestionValidationV01Task</c>, differing in that GD owns its own aligner and
/// calls <see cref="ValidationPipeline.RunFromAlignedGated{T}"/> (not <c>RunFromParsedGated</c>).
/// A GD-local section-header gate (<see cref="GdSectionHeaderGate"/>) runs pre-align; if it fires,
/// the task still Succeeds (section-header mismatch is a data finding, not a task failure).
/// <para>
/// Parameters: <c>currentStructureFullFilename</c> (GD v01 structure file, e.g. <c>configs/gd-v01.json</c>;
/// governs the current response and the template) and <c>previousStructureFullFilename</c> (GD v01
/// structure file of the previous year; governs the previous response). Both are v01 and so have the
/// same column roles, but the auditor's template may change between years within v01 — section rows,
/// section names, column headers (typo fixes, dates) and even column positions — so the previous
/// response is gated, parsed and DV-patched with its own file. Each states the sheet, columns,
/// sections and row-2 headers the structure gate checks (see <see cref="GdStructure"/>); both are
/// absolute, or relative to the application directory (AppContext.BaseDirectory). Naming one file
/// twice gives exactly the single-structure behaviour. Task settings: <c>deviationThreshold</c>
/// (required) and <c>severityOverrides</c> (optional) — see <see cref="ValidationTaskSettings"/>.
/// Optional <c>allowedEmptyAnswersFullFilename</c>: a <see cref="AllowedEmptyAnswerList"/> file
/// (mirroring the CURRENT structure file's questionnaire/version) listing answers whose H and L cells
/// may be blank (while H is blank, its requested explanations in K are not required either); every
/// listed answer must exist in the empty template, or the task fails.
/// Optional <c>consistencyRulesFullFilename</c>: a <see cref="ConsistencyRuleList"/> file (same questionnaire and
/// version as the CURRENT structure file) with rules between numeric answers of the current response; every answer
/// a rule uses must be a numeric answer of the empty template, or the task fails.
/// Optional <c>requestedDataNotApplicable</c>: the <c>RequestedData</c> text of findings the requested data
/// does not apply to (default <c>N/A</c>; see <see cref="RequestedDataParameter"/>).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>.
/// Output: <c>report</c>.
/// Succeeded semantics: false only on missing/invalid parameters, unreadable/missing files or an
/// invalid structure file. A finding is data, not a failure.
/// </para>
/// </remarks>
public sealed class GeneralDataValidationV01Task : IWorkflowTask
{
    private readonly IExcelStructureReader _structureReader;
    private readonly OverlappingRuleCollector _overlappingRules;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<GeneralDataValidationV01Task> _logger;

    public GeneralDataValidationV01Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<GeneralDataValidationV01Task> logger)
    {
        _structureReader = _overlappingRules = new OverlappingRuleCollector(structureReader);
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "GeneralDataValidation_v01";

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

            // Optional: answers the current response may leave empty (AllowedEmptyAnswerList).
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
            if (!File.Exists(currentPath))   missing.Add($"currentResponse: {currentPath}");
            if (!File.Exists(templatePath))  missing.Add($"emptyTemplate: {templatePath}");
            if (!File.Exists(previousPath))  missing.Add($"previousResponse: {previousPath}");

            if (missing.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "File(s) not found: " + string.Join("; ", missing), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            GdStructure structure;
            try
            {
                var structureJson = await JsonTextFile.ReadAsync(currentStructurePath, ct);
                structure = GdStructureLoader.Load(structureJson, "v01");
            }
            catch (ConfigException ex)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Structure file error ({currentStructurePath}): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // Loading as v01 also guarantees the same column roles as the current file; only the
            // geometry (letters, headers, sections, sheet name) may differ.
            GdStructure previousStructure;
            try
            {
                var json = await JsonTextFile.ReadAsync(previousStructurePath, ct);
                previousStructure = GdStructureLoader.Load(json, "v01");
            }
            catch (ConfigException ex)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Structure file error ({previousStructurePath}): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // The task settings govern the findings; the previous file contributes geometry only
            // (columns, sheet, sections), so its config carries no threshold and no overrides.
            var config = structure.ToV01Config(settings!.DeviationThreshold, settings.SeverityOverrides, settings.DeviationMinimumValue);
            var previousConfig = previousStructure.ToV01Config(
                0, new Dictionary<string, FindingEvaluation>());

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
            var profile        = GdV01Profile.Build(config, allowedEmpty?.Keys, previousConfig.XrefIdColumn, consistencyRules)
                with { RequestedDataNotApplicable = requestedDataNotApplicable };
            // The profile is built from the previous config only for its Layout, so the previous file's
            // sections are laid out exactly as the current file's are.
            var previousLayout = GdV01Profile.Build(previousConfig).Layout;

            // The structure gate checks the headers stated in the two structure files themselves. Both
            // files share the SchemaRef gd/v01, so each gets its own mediator; the gate runs current and
            // template first, then previous — the same order (and so the same findings) as one gate.
            var gate = VerifyStructure(currentPath, templatePath, structure, previousPath, previousStructure, requestedDataNotApplicable);
            if (gate.AssetFailed)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Worksheet-structure schema asset error: {gate.AssetErrorReason}",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var severityOverrides = config.SeverityOverrides;

            // Parse each workbook with its own structure file's geometry.
            var parseMessages = new List<TaskMessage>();
            var cur = GdV01QuestionParser.Parse(
                _overlappingRules.ReadRows(currentPath,  config.SheetName, profile.Layout), profile.Layout, config, parseMessages);
            var tmp = GdV01QuestionParser.Parse(
                _overlappingRules.ReadRows(templatePath, config.SheetName, profile.Layout), profile.Layout, config, parseMessages);
            var prv = GdV01QuestionParser.Parse(
                _overlappingRules.ReadRows(previousPath, previousConfig.SheetName, previousLayout), previousLayout, previousConfig, parseMessages);
            messages.AddRange(parseMessages);

            // GD-local section-header gate (pre-align, fail-loud). A section-header mismatch in any
            // workbook halts further processing — a wrong header invalidates section-anchored semantics.
            // The task still Succeeds: this is a data/structure finding, not an unrecoverable error.
            var headerFindings = GdSectionHeaderGate.Verify(cur, tmp, prv, severityOverrides, requestedDataNotApplicable);
            ValidationRunResult runResult;
            if (headerFindings.Count > 0)
            {
                runResult = new ValidationRunResult(headerFindings, Halted: true);
            }
            else
            {
                // Every listed allowed-empty answer must exist in the empty template, so a typo cannot
                // silently stop protecting an answer. Skipped when the template cannot be trusted (it
                // failed the structure gate or has malformed keys): that run already reports a Fatal.
                if (allowedEmpty is not null && gate.StructureFindings.Count == 0 && tmp.Malformed.Count == 0)
                {
                    var unknown = allowedEmpty.NotIn(tmp.Questions.SelectMany(q =>
                        q.Answers.Select(a => AllowedEmptyAnswerList.AnswerKey(q.XrefId, a.AnswerId))));
                    if (unknown.Count > 0)
                    {
                        messages.Add(new(MessageSeverity.Error,
                            $"Allowed-empty answers file error ({allowedEmptyPath}): not in the empty template: " +
                            $"{string.Join(", ", unknown)}.", DateTimeOffset.Now));
                        return new TaskResult(Succeeded: false, messages, sw.Elapsed);
                    }
                }

                // Patch DV fields, then align, then run the gated pipeline.
                var patchedCurrentQs  = GdDvPatcher.Patch(_structureReader, currentPath,  config.SheetName, config, cur.Questions);
                var patchedTemplateQs = GdDvPatcher.Patch(_structureReader, templatePath, config.SheetName, config, tmp.Questions);
                var patchedPreviousQs = GdDvPatcher.Patch(_structureReader, previousPath, previousConfig.SheetName, previousConfig, prv.Questions, resolveLists: false);

                // Every answer a consistency rule uses must be a numeric answer of the empty template, so a typo cannot
                // silently switch a rule off. Skipped, as above, when the template cannot be trusted.
                if (gate.StructureFindings.Count == 0 && tmp.Malformed.Count == 0
                    && ConsistencyRuleParameter.TemplateError(consistencyRules, consistencyRulesPath,
                        patchedTemplateQs.SelectMany(q =>
                            q.Answers.Select(a => (AllowedEmptyAnswerList.AnswerKey(q.XrefId, a.AnswerId), a.AnswerDvType)))) is { } rulesError)
                {
                    messages.Add(new(MessageSeverity.Error, rulesError, DateTimeOffset.Now));
                    return new TaskResult(Succeeded: false, messages, sw.Elapsed);
                }

                var patchedCurrent  = new GdV01ParseResult(patchedCurrentQs,  cur.Malformed, cur.SectionHeaderMismatches);
                var patchedTemplate = new GdV01ParseResult(patchedTemplateQs, tmp.Malformed, tmp.SectionHeaderMismatches);
                var patchedPrevious = new GdV01ParseResult(patchedPreviousQs, prv.Malformed, prv.SectionHeaderMismatches);

                var alignment = GdV01Aligner.Align(patchedCurrent, patchedTemplate, patchedPrevious);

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
            ctx.Logger.LogError(ex, "GD v01 validation failed: {Message}", ex.Message);
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    private StructureGateResult VerifyStructure(
        string currentPath, string templatePath, GdStructure structure,
        string previousPath, GdStructure previousStructure, string requestedDataNotApplicable)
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

    private InMemoryWorksheetStructureMediator MediatorFor(GdStructure structure) =>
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
