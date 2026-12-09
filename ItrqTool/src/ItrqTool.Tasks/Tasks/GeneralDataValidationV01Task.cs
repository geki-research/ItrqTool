using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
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
/// <see cref="GdDvPatcher"/>, aligns with <see cref="GdV01Aligner"/>, and writes a
/// <see cref="ValidationReport"/> JSON to the <c>report</c> output.
/// </summary>
/// <remarks>
/// Mirrors <c>RiskLevelQuestionValidationV01Task</c>, differing in that GD owns its own aligner and
/// calls <see cref="ValidationPipeline.RunFromAlignedGated{T}"/> (not <c>RunFromParsedGated</c>).
/// A GD-local section-header gate (<see cref="GdSectionHeaderGate"/>) runs pre-align; if it fires,
/// the task still Succeeds (section-header mismatch is a data finding, not a task failure).
/// <para>
/// Parameters: <c>structureFullFilename</c> — the GD v01 structure file (<see cref="GdStructure"/>,
/// e.g. <c>configs/gd-v01.json</c>; absolute, or relative to the application directory
/// (AppContext.BaseDirectory)), which supplies the sheet, columns, sections AND the row-2 headers the
/// structure gate checks; plus the task settings <c>deviationThreshold</c> (required) and
/// <c>severityOverrides</c> (optional) — see <see cref="GdValidationParameters"/>. Optional
/// <c>allowedEmptyAnswersFullFilename</c>: a <see cref="GdAllowedEmptyAnswers"/> file (mirroring the
/// structure file's questionnaire/version) listing answers whose H and L cells may be blank; every
/// listed answer must exist in the empty template, or the task fails.
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>.
/// Output: <c>report</c>.
/// Succeeded semantics: false only on missing/invalid parameters, unreadable/missing files or an
/// invalid structure file. A finding is data, not a failure.
/// </para>
/// </remarks>
public sealed class GeneralDataValidationV01Task : IWorkflowTask
{
    private readonly IExcelStructureReader _structureReader;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<GeneralDataValidationV01Task> _logger;

    public GeneralDataValidationV01Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<GeneralDataValidationV01Task> logger)
    {
        _structureReader = structureReader;
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "GeneralDataValidation_v01";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            if (!TryGetParam(ctx, "structureFullFilename", out var structurePathRaw))
            {
                messages.Add(new(MessageSeverity.Error,
                    "Required parameter missing or empty: structureFullFilename.",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }
            var structurePath = ConfigPathResolver.Resolve(structurePathRaw);

            var parameterErrors = GdValidationParameters.TryParse(ctx.Parameters, withTriggers: false, out var settings);
            if (parameterErrors.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "Invalid task parameter(s): " + string.Join(" ", parameterErrors), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // Optional: answers the current response may leave empty (GdAllowedEmptyAnswers).
            var allowedEmptyPath = TryGetParam(ctx, "allowedEmptyAnswersFullFilename", out var allowedEmptyRaw)
                ? ConfigPathResolver.Resolve(allowedEmptyRaw)
                : null;

            if (!TryGetInput(ctx, "currentResponse", out var currentPath, messages) ||
                !TryGetInput(ctx, "emptyTemplate", out var templatePath, messages) ||
                !TryGetInput(ctx, "previousResponse", out var previousPath, messages))
            {
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var reportPath = ctx.OutputPaths["report"];

            var missing = new List<string>();
            if (!File.Exists(structurePath)) missing.Add($"structureFullFilename: {structurePath}");
            if (allowedEmptyPath is not null && !File.Exists(allowedEmptyPath))
                missing.Add($"allowedEmptyAnswersFullFilename: {allowedEmptyPath}");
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
                var structureJson = await File.ReadAllTextAsync(structurePath, ct);
                structure = GdStructureLoader.Load(structureJson, "v01");
            }
            catch (ConfigException ex)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Structure file error ({structurePath}): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }
            var config = structure.ToV01Config(settings!.DeviationThreshold, settings.SeverityOverrides);

            GdAllowedEmptyAnswers? allowedEmpty = null;
            if (allowedEmptyPath is not null)
            {
                try
                {
                    var allowedEmptyJson = await File.ReadAllTextAsync(allowedEmptyPath, ct);
                    allowedEmpty = GdAllowedEmptyAnswers.Load(allowedEmptyJson, structure.SchemaRef);
                }
                catch (ConfigException ex)
                {
                    messages.Add(new(MessageSeverity.Error,
                        $"Allowed-empty answers file error ({allowedEmptyPath}): {ex.Message}", DateTimeOffset.Now));
                    return new TaskResult(Succeeded: false, messages, sw.Elapsed);
                }
            }

            ct.ThrowIfCancellationRequested();

            var profile = GdV01Profile.Build(config, allowedEmpty?.Keys);

            // The structure gate checks the headers stated in the structure file itself.
            var mediator = new InMemoryWorksheetStructureMediator(
                _structureReader, _strategies,
                new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema>
                {
                    [structure.SchemaRef] = structure.ToWorksheetSchema(),
                });
            var gate = StructureGate.VerifyAll(mediator, new[] {
                (currentPath,  structure.SchemaRef),
                (templatePath, structure.SchemaRef),
                (previousPath, structure.SchemaRef),
            });
            if (gate.AssetFailed)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Worksheet-structure schema asset error: {gate.AssetErrorReason}",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var severityOverrides = config.SeverityOverrides;

            // Parse each workbook.
            var parseMessages = new List<TaskMessage>();
            var cur = GdV01QuestionParser.Parse(
                _structureReader.ReadRows(currentPath,  config.SheetName), profile.Layout, config, parseMessages);
            var tmp = GdV01QuestionParser.Parse(
                _structureReader.ReadRows(templatePath, config.SheetName), profile.Layout, config, parseMessages);
            var prv = GdV01QuestionParser.Parse(
                _structureReader.ReadRows(previousPath, config.SheetName), profile.Layout, config, parseMessages);
            messages.AddRange(parseMessages);

            // GD-local section-header gate (pre-align, fail-loud). A section-header mismatch in any
            // workbook halts further processing — a wrong header invalidates section-anchored semantics.
            // The task still Succeeds: this is a data/structure finding, not an unrecoverable error.
            var headerFindings = GdSectionHeaderGate.Verify(cur, tmp, prv, severityOverrides);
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
                        q.Answers.Select(a => GdAllowedEmptyAnswers.AnswerKey(q.XrefId, a.AnswerId))));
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
                var patchedPreviousQs = GdDvPatcher.Patch(_structureReader, previousPath, config.SheetName, config, prv.Questions);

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
