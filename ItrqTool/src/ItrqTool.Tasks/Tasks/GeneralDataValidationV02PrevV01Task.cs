using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.GeneralData;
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
/// Parameters: <c>currentStructureFullFilename</c> (GD v02 structure file, e.g. <c>configs/gd-v02.json</c>;
/// governs the current response and the template) and <c>previousStructureFullFilename</c> (GD v01
/// structure file, e.g. <c>configs/gd-v01.json</c>; governs the previous response). Each states its
/// version's sheet, columns, sections and the row-2 headers the structure gate checks (see
/// <see cref="GdStructure"/>); both are absolute, or relative to the application directory
/// (AppContext.BaseDirectory). Task settings: <c>deviationThreshold</c> and
/// <c>materialChangeExplanationTriggers</c> (required) and <c>severityOverrides</c> (optional) — see
/// <see cref="ValidationTaskSettings"/>. Optional <c>allowedEmptyAnswersFullFilename</c>: a
/// <see cref="AllowedEmptyAnswerList"/> file mirroring the CURRENT structure file's questionnaire/version
/// (it affects current-response checks only), listing answers whose H and L cells may be blank (while H
/// is blank, its requested explanations in K are not required either); every
/// listed answer must exist in the empty template, or the task fails.
/// Optional <c>consistencyRulesFullFilename</c>: a <see cref="ConsistencyRuleList"/> file (same questionnaire and
/// version as the CURRENT structure file) with rules between numeric answers of the current response; every answer
/// a rule uses must be a numeric answer of the empty template, or the task fails.
/// Optional <c>requestedDataNotApplicable</c>: the <c>RequestedData</c> text of findings the requested data
/// does not apply to (default <c>N/A</c>; see <see cref="RequestedDataParameter"/>).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>. Output: <c>report</c>.
/// Succeeded semantics: false only on missing/invalid parameters, missing inputs/files, an invalid
/// structure file, a schema asset error, or an unexpected exception. A finding is data, not a failure.
/// </para>
/// </remarks>
public sealed class GeneralDataValidationV02PrevV01Task : IWorkflowTask
{
    private readonly IExcelStructureReader _structureReader;
    private readonly OverlappingRuleCollector _overlappingRules;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<GeneralDataValidationV02PrevV01Task> _logger;

    public GeneralDataValidationV02PrevV01Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<GeneralDataValidationV02PrevV01Task> logger)
    {
        _structureReader = _overlappingRules = new OverlappingRuleCollector(structureReader);
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "GeneralDataValidation_v02_prev_v01";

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

            var parameterErrors = ValidationTaskSettings.TryParse(ctx.Parameters, withTriggers: true, out var settings);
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

            GdStructure structure;
            try
            {
                var json = await JsonTextFile.ReadAsync(currentStructurePath, ct);
                structure = GdStructureLoader.Load(json, "v02");
            }
            catch (ConfigException ex)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Structure file error ({currentStructurePath}): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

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
            var config = structure.ToV02Config(
                settings!.DeviationThreshold, settings.MaterialChangeExplanationTriggers, settings.SeverityOverrides,
                settings.DeviationMinimumValue);
            var previousConfig = previousStructure.ToV01Config(
                0, new Dictionary<string, FindingEvaluation>());

            // The list affects the current response only, so it must mirror the CURRENT structure file.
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
            var profile        = GdV02Profile.Build(config, previousConfig.XrefIdColumn, allowedEmpty?.Keys, consistencyRules)
                with { RequestedDataNotApplicable = requestedDataNotApplicable };
            // The v01 profile is built only for its Layout, so the previous file's sections are laid out
            // exactly as GD v01 validation lays them out.
            var previousLayout = GdV01Profile.Build(previousConfig).Layout;

            // The structure gate checks the headers stated in the two structure files themselves.
            var mediator = new InMemoryWorksheetStructureMediator(
                _structureReader, _strategies,
                new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema>
                {
                    [structure.SchemaRef]         = structure.ToWorksheetSchema(),
                    [previousStructure.SchemaRef] = previousStructure.ToWorksheetSchema(),
                });
            var gate = StructureGate.VerifyAll(mediator, new[] {
                (currentPath,  structure.SchemaRef),
                (templatePath, structure.SchemaRef),
                (previousPath, previousStructure.SchemaRef),
            }, requestedDataNotApplicable);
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
                _overlappingRules.ReadRows(currentPath,  config.SheetName, profile.Layout), profile.Layout, config, parseMessages);
            var tmp = GdV02QuestionParser.Parse(
                _overlappingRules.ReadRows(templatePath, config.SheetName, profile.Layout), profile.Layout, config, parseMessages);
            var prv = GdV01QuestionParser.Parse(
                _overlappingRules.ReadRows(previousPath, previousConfig.SheetName, previousLayout), previousLayout, previousConfig, parseMessages);
            messages.AddRange(parseMessages);

            // GD-local section-header gate (pre-align, fail-loud): a mismatch halts further processing,
            // but the task still Succeeds — it is a data/structure finding.
            var headerFindings = GdSectionHeaderGate.Verify(
                cur.SectionHeaderMismatches, tmp.SectionHeaderMismatches, prv.SectionHeaderMismatches,
                severityOverrides, requestedDataNotApplicable);
            ValidationRunResult runResult;
            if (headerFindings.Count > 0)
            {
                runResult = new ValidationRunResult(headerFindings, Halted: true);
            }
            else
            {
                // Every listed allowed-empty answer must exist in the empty template, so a typo cannot
                // silently stop protecting an answer. Skipped when the template cannot be trusted (a
                // structure-gate mismatch or malformed keys): that run already reports a Fatal.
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
                    Questions = GdDvPatcher.Patch(_structureReader, previousPath, previousConfig.SheetName, previousConfig, prv.Questions, resolveLists: false)
                };

                // Every answer a consistency rule uses must be a numeric answer of the empty template, so a typo cannot
                // silently switch a rule off. Skipped, as above, when the template cannot be trusted.
                if (gate.StructureFindings.Count == 0 && tmp.Malformed.Count == 0
                    && ConsistencyRuleParameter.TemplateError(consistencyRules, consistencyRulesPath,
                        patchedTemplate.Questions.SelectMany(q =>
                            q.Answers.Select(a => (AllowedEmptyAnswerList.AnswerKey(q.XrefId, a.AnswerId), a.AnswerDvType)))) is { } rulesError)
                {
                    messages.Add(new(MessageSeverity.Error, rulesError, DateTimeOffset.Now));
                    return new TaskResult(Succeeded: false, messages, sw.Elapsed);
                }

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
